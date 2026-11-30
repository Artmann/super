using System.Runtime.InteropServices;
using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Rendition.Vulkan;
using BlendFactor = Rendition.Gpu.BlendFactor;

namespace Rendition.Passes;

/// <summary>
/// Lays decals onto the G-buffer after the opaque surfaces are drawn and before they're lit, through the GPU layer.
/// Each decal is one instance of a cube drawn round its box. Its fragment shader finds the surface already drawn at
/// each pixel from depth, keeps the pixels inside the box, and blends the material's colour into the base colour
/// target and its normal and roughness into the normal target. The normal target is read from a copy taken before the
/// pass, as it is also written. The layer moves the targets in and back out to rest ready to sample. On a backend
/// without the bindless table, such as the browser's, group 1 holds one material's textures, so the decals are drawn in
/// runs of one material each, in their order.
/// </summary>
internal sealed unsafe class DecalPass : IDisposable
{
    private readonly GpuDevice _gpu;
    private readonly ResourceTable _resources;
    private readonly PipelineId _pipeline;
    private readonly FrameBuffers _buffers;
    private readonly ImageGroup _targets;
    private readonly MaterialGroups? _materials;
    private readonly GpuDecal[] _packed = new GpuDecal[DecalBatch.MaxDecals];

    public DecalPass(GpuDevice device, GroupLayoutId frameSetLayout, ResourceTable resources, int framesInFlight)
    {
        _gpu = device;
        _resources = resources;
        _materials = resources.Bindless is null ? new MaterialGroups(device, resources) : null;
        _buffers = new FrameBuffers(device, framesInFlight, DecalBatch.MaxDecals * sizeof(GpuDecal), BufferUsage.Vertex);
        _targets = new ImageGroup(_gpu, _gpu.CreateSampler(new SamplerDescription(SamplerFilter.Nearest)));

        // The colour blends over the base colour by the decal's alpha, leaving metallic in alpha alone. The normal
        // target is written whole: the shader has already mixed in what was there. Only the cube's far faces are
        // drawn, so each pixel is shaded once, even with the camera inside the box. The frame's set and the bindless
        // table are made outside the layer, so their layouts are lent; group 2 is the pass's own.
        _pipeline = _gpu.CreateRenderPipeline(new RenderPipelineDescription
        {
            VertexShader = _gpu.CreateShader("decal.vert"),
            FragmentShader = _gpu.CreateShader("decal.frag"),
            Targets =
            [
                new ColorTargetState(GBuffer.BaseColorFormat,
                    new BlendState(BlendFactor.SrcAlpha, BlendFactor.OneMinusSrcAlpha, BlendFactor.Zero, BlendFactor.One), ColorWrites.Color),
                new ColorTargetState(GBuffer.NormalFormat),
            ],
            Vertices = [new VertexLayout(sizeof(GpuDecal), PerInstance: true, InstanceAttributes())],
            Cull = CullMode.Front,
            Groups = [frameSetLayout, resources.Group.Layout, default],
        });
    }

    // Each decal is one instance: its box's matrix and the inverse, a row to a location, then its weights and material.
    private static VertexAttribute[] InstanceAttributes()
    {
        int box = (int)Marshal.OffsetOf<GpuDecal>(nameof(GpuDecal.Box));
        int inverse = (int)Marshal.OffsetOf<GpuDecal>(nameof(GpuDecal.Inverse));
        return
        [
            new(0, VertexFormat.Float32x4, box),
            new(1, VertexFormat.Float32x4, box + 16),
            new(2, VertexFormat.Float32x4, box + 32),
            new(3, VertexFormat.Float32x4, box + 48),
            new(4, VertexFormat.Float32x4, inverse),
            new(5, VertexFormat.Float32x4, inverse + 16),
            new(6, VertexFormat.Float32x4, inverse + 32),
            new(7, VertexFormat.Float32x4, inverse + 48),
            new(8, VertexFormat.Float32x4, (int)Marshal.OffsetOf<GpuDecal>(nameof(GpuDecal.Weights))),
            new(9, VertexFormat.Uint32, (int)Marshal.OffsetOf<GpuDecal>(nameof(GpuDecal.Material))),
        ];
    }

    /// <summary>How many decals the last <see cref="Prepare"/> packed.</summary>
    public int Count { get; private set; }

    /// <summary>
    /// Points the pass at the current depth and normal copy. Makes its bind group again, so it must only be called
    /// while the GPU is idle, as after a resize.
    /// </summary>
    public void WriteTargets(ViewId depth, ViewId normalCopy) =>
        _targets.Make(_pipeline, 2, [("depthTexture", depth), ("normalCopy", normalCopy)]);

    /// <summary>Checks the decals and packs them, throwing before anything is recorded if one can't be drawn.</summary>
    public void Prepare(ReadOnlySpan<DecalDraw> decals)
    {
        Count = 0;
        DecalBatch.Pack(decals, _packed);
        Count = decals.Length;
    }

    /// <summary>Copies the prepared decals to the buffer of the given frame in flight, which the GPU must be done with.</summary>
    public void Upload(int frameIndex) =>
        _buffers.Write<GpuDecal>(frameIndex, _packed.AsSpan(0, Count));

    /// <summary>
    /// Draws the uploaded decals over the base colour and normal targets, keeping what the opaque
    /// draws left in them, while sampling depth and the normal copy.
    /// </summary>
    public void Record(CommandList list, GBuffer targets, BindGroupId frameSet, int frameIndex)
    {
        list.BeginRenderPass([new ColorTarget(targets.BaseColor.Id, LoadOp.Load, default), new ColorTarget(targets.Normal.Id, LoadOp.Load, default)], null);
        list.SetPipeline(_pipeline);
        list.SetBindGroups([frameSet, _resources.GroupFor(_pipeline, 1), _targets.Id]);
        list.SetVertexBuffer(0, _buffers[frameIndex], 0);

        // A cube is 36 corners, made in the vertex shader from the corner's number.
        if (_materials is null)
        {
            list.Draw(36, Count, 0, 0);
        }
        else
        {
            DrawRuns(list, _materials);
        }

        list.EndPass();
    }

    // Each run of decals with one material, with that material's group, so later decals still blend over earlier ones.
    private void DrawRuns(CommandList list, MaterialGroups materials)
    {
        int start = 0;
        while (start < Count)
        {
            uint material = _packed[start].Material;
            int end = start + 1;
            while (end < Count && _packed[end].Material == material)
            {
                end++;
            }

            list.SetBindGroup(1, materials.For(_pipeline, new MaterialHandle((int)material)));
            list.Draw(36, end - start, 0, start);
            start = end;
        }
    }

    public void Dispose()
    {
        _materials?.Dispose();
        _targets.Dispose();
        _buffers.Dispose();
        _gpu.Destroy(_pipeline);
    }
}
