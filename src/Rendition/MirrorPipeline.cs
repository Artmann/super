using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// How the planar reflection draws: mirror.vert and mirror.frag, culled and two-sided, and a set of their own with the
/// light probes' atlases, the sun's cascades and the environment's irradiance. See <see cref="PlanarStage"/>.
/// </summary>
internal sealed unsafe class MirrorPipeline : IDisposable
{
    // Where the surface stands, faces and is skinned, and its texture coordinates: what mirror.vert reads.
    private static readonly VertexLayout[] MirrorVertices = SceneDraws.Reading(0, 1, 3, 4, 5);

    private readonly GpuDevice _gpu;
    private readonly ResourceTable _resources;
    private readonly LitCaptureGroup _lights;
    private readonly SceneList _list;
    private readonly List<PipelineVariants> _pipelines = [];

    public MirrorPipeline(GpuDevice device, DescriptorKit kit, ResourceTable resources)
    {
        _gpu = device;
        _resources = resources;
        _lights = new LitCaptureGroup(device, (kit.Linear, kit.Shadow), "mirrorSunShadow", environment: true, resources.Baked);
        _list = new SceneList(device, kit.FrameGroup, resources, _lights.Layout);

        var hdr = new ColorTargetState(GBuffer.HdrFormat);
        _pipelines.Add(_list.Make(new RenderPipelineDescription
        {
            VertexShader = _gpu.CreateShader("mirror.vert"),
            FragmentShader = _gpu.CreateShader("mirror.frag"),
            Targets = [hdr, hdr],
            Vertices = MirrorVertices,
            Depth = new DepthState(GpuFormat.Depth32Float, CompareFunction.Greater, Write: true),
        }));
    }

    /// <summary>
    /// Points the mirror at the light probes' atlases and the environment's irradiance, for the soft light, and at the
    /// sun's cascades. Call again, while the GPU is idle, whenever any is made anew.
    /// </summary>
    public void WriteSet(in LitCaptureTextures textures) => _lights.Write(textures);

    /// <summary>
    /// Draws the scene's solid surfaces into the mirror's targets, both layers cleared to nothing drawn and the depth to
    /// the far plane. With a <paramref name="region"/>, only inside it, on the picture's side.
    /// </summary>
    public void Draw(CommandList list, BindGroupId frameSet, in SceneGeometry geometry, MirrorTargets targets,
        PlanarRegion? region)
    {
        var into = _list.Begin(list);
        into.Commands.SetBindGroup(0, frameSet);
        into.Commands.SetBindGroup(2, _lights.Id);
        ReadOnlySpan<ColorTarget> layers =
        [
            new(targets.LayerViews[0], LoadOp.Clear, default),
            new(targets.LayerViews[1], LoadOp.Clear, default),
        ];
        into.Commands.BeginRenderPass(layers, new DepthTarget(targets.Depth, LoadOp.Clear, 0f, ReadOnly: false));
        if (region is { } part)
        {
            var (x, y, width, height) = part.Mirrored.Pixels((int)targets.Extent.Width, (int)targets.Extent.Height);
            into.Commands.SetScissor(x, y, width, height);
        }

        SceneDraws.Record(into, new ScenePipelines(_pipelines, _resources), geometry, new SceneDrawOptions(ScenePass.Opaque));
        into.Commands.EndPass();
    }

    public void Dispose()
    {
        _list.Dispose();
        _lights.Dispose();
    }
}
