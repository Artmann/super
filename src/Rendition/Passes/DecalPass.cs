using System.Runtime.InteropServices;
using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Rendition.Vulkan;
using BlendFactor = Rendition.Gpu.BlendFactor;

namespace Rendition.Passes;

/// <summary>
/// What one view's decals read: its depth, and its normals or the copy of them, for each of the pass's two pipelines.
/// Empty until <see cref="DecalPass.WriteTargets"/>.
/// </summary>
internal sealed class DecalReads(GpuDevice gpu, SamplerId nearest) : IDisposable
{
    /// <summary>For the decals that change the normals, which read the copy.</summary>
    public ImageGroup Whole { get; } = new(gpu, nearest);

    /// <summary>For the decals of colour alone, which read the normals themselves.</summary>
    public ImageGroup Color { get; } = new(gpu, nearest);

    public void Dispose()
    {
        Whole.Dispose();
        Color.Dispose();
    }
}

/// <summary>
/// Lays decals onto the G-buffer after the opaque surfaces are drawn and before they're lit, through the GPU layer.
/// Each decal is one instance of a cube drawn round its box. Its fragment shader finds the surface already drawn at
/// each pixel from depth, keeps the pixels inside the box, and blends the material's colour into the base colour
/// target and its normal and roughness into the normal target. The normal target is read from a copy taken before the
/// pass, as it is also written, unless every decal of the frame lays only its colour (<see cref="ColorOnly"/>). The
/// layer moves the targets in and back out to rest ready to sample. On a backend without the bindless table, such as the
/// browser's, group 1 holds one material's textures, so the decals are drawn in runs of one material each, in their order.
/// </summary>
internal sealed unsafe class DecalPass : IDisposable
{
    private readonly GpuDevice _gpu;
    private readonly ResourceTable _resources;
    private readonly FrameBuffers _buffers;

    // The pipeline that lays colour, normal and roughness, and the one that lays colour alone.
    private readonly PipelineId _whole;
    private readonly PipelineId _color;
    private readonly MaterialGroups? _materials;
    private readonly GpuDecal[] _packed = new GpuDecal[DecalBatch.MaxDecals];

    public DecalPass(GpuDevice device, GroupLayoutId frameSetLayout, ResourceTable resources, int framesInFlight)
    {
        _gpu = device;
        _resources = resources;
        _materials = resources.Table is null ? new MaterialGroups(device, resources) : null;
        _buffers = new FrameBuffers(device, framesInFlight, DecalBatch.MaxDecals * sizeof(GpuDecal), BufferUsage.Vertex);

        // The colour blends over the base colour by the decal's alpha, leaving metallic in alpha alone. The normal
        // target is written whole: the shader has already mixed in what was there.
        var color = new ColorTargetState(GBuffer.BaseColorFormat,
            new BlendState(BlendFactor.SrcAlpha, BlendFactor.OneMinusSrcAlpha, BlendFactor.Zero, BlendFactor.One), ColorWrites.Color);
        _whole = Make(frameSetLayout, "decal.frag", [color, new ColorTargetState(GBuffer.NormalFormat)]);
        _color = Make(frameSetLayout, "decal_color.frag", [color]);
    }

    // Only the cube's far faces are drawn, so each pixel is shaded once, even with the camera inside the box. The frame's
    // set and the bindless table are made outside the layer, so their layouts are lent; group 2 is the pass's own.
    private PipelineId Make(GroupLayoutId frameSetLayout, string fragment, ReadOnlySpan<ColorTargetState> targets) =>
        _gpu.CreateRenderPipeline(new RenderPipelineDescription
        {
            VertexShader = _gpu.CreateShader("decal.vert"),
            FragmentShader = _gpu.CreateShader(fragment),
            Targets = targets,
            Vertices = [new VertexLayout(sizeof(GpuDecal), PerInstance: true, InstanceAttributes())],
            Cull = CullMode.Front,
            Groups = [frameSetLayout, _resources.Group.Layout, default],
        });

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
    /// Whether none of the prepared decals changes the normals or the roughness, so the pass doesn't write the normal
    /// target, and reads it in place of the copy.
    /// </summary>
    public bool ColorOnly { get; private set; }

    /// <summary>
    /// Points a view's reads at its depth, its normals and their copy. Makes their bind groups again, so it must only be
    /// called while the GPU is idle, as after a resize.
    /// </summary>
    public void WriteTargets(DecalReads reads, ViewId depth, ViewId normal, ViewId normalCopy)
    {
        reads.Whole.Make(_whole, 2, [("depthTexture", depth), ("normalsUnder", normalCopy)]);
        reads.Color.Make(_color, 2, [("depthTexture", depth), ("normalsUnder", normal)]);
    }

    /// <summary>Checks the decals and packs them, throwing before anything is recorded if one can't be drawn.</summary>
    public void Prepare(ReadOnlySpan<DecalDraw> decals)
    {
        Count = 0;
        DecalBatch.Pack(decals, _packed);
        Count = decals.Length;
        ColorOnly = LayOnlyColor(decals);
    }

    private static bool LayOnlyColor(ReadOnlySpan<DecalDraw> decals)
    {
        foreach (ref readonly var decal in decals)
        {
            if (decal.Blend.Normal > 0f || decal.Blend.Roughness > 0f)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Copies the prepared decals to the buffer of the given frame in flight, which the GPU must be done with.</summary>
    public void Upload(int frameIndex) =>
        _buffers.Write<GpuDecal>(frameIndex, _packed.AsSpan(0, Count));

    /// <summary>
    /// Draws the uploaded decals over the base colour and normal targets, keeping what the opaque
    /// draws left in them, while sampling depth and the normal copy. With <see cref="ColorOnly"/>, over the base colour
    /// alone, sampling the normal target.
    /// </summary>
    public void Record(CommandList list, (GBuffer Targets, DecalReads Reads) view, BindGroupId frameSet, int frameIndex)
    {
        var targets = view.Targets;
        var (pipeline, reads) = ColorOnly ? (_color, view.Reads.Color) : (_whole, view.Reads.Whole);
        ReadOnlySpan<ColorTarget> into = [new(targets.BaseColor.Id, LoadOp.Load, default), new(targets.Normal.Id, LoadOp.Load, default)];
        list.BeginRenderPass(ColorOnly ? into[..1] : into, null);
        list.SetPipeline(pipeline);
        list.SetBindGroups([frameSet, _resources.GroupFor(pipeline, 1), reads.Id]);
        list.SetVertexBuffer(0, _buffers[frameIndex], 0);

        // A cube is 36 corners, made in the vertex shader from the corner's number.
        if (_materials is null)
        {
            list.Draw(36, Count, 0, 0);
        }
        else
        {
            DrawRuns(list, _materials, pipeline);
        }

        list.EndPass();
    }

    // Each run of decals with one material, with that material's group, so later decals still blend over earlier ones.
    private void DrawRuns(CommandList list, MaterialGroups materials, PipelineId pipeline)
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

            list.SetBindGroup(1, materials.For(pipeline, new MaterialHandle((int)material)));
            list.Draw(36, end - start, 0, start);
            start = end;
        }
    }

    public void Dispose()
    {
        _materials?.Dispose();
        _buffers.Dispose();
        _gpu.Destroy(_whole);
        _gpu.Destroy(_color);
    }
}
