using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// How the planar reflection draws: mirror.vert and mirror.frag, culled and two-sided, and a set of their own with the
/// light probes' atlases, the sun's cascades and the environment's irradiance. A surface shader with a mirror part, its
/// own code built with SURFACE_MIRROR, draws with that instead, placed by mirror_surface.vert. The pipelines are
/// numbered as the G-buffer's surface shaders are, so a material picks its own. See <see cref="PlanarStage"/>.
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

    // mirror_surface.vert, and mirror_surface_channels.vert for mirror parts that read a mesh's channels, made when the
    // first mirror part that needs one is added. The web never has one.
    private ShaderId? _surfacePlain;
    private ShaderId? _surfaceChannels;

    public MirrorPipeline(GpuDevice device, DescriptorKit kit, ResourceTable resources)
    {
        _gpu = device;
        _resources = resources;
        _lights = new LitCaptureGroup(device, (kit.Linear, kit.Shadow), "mirrorSunShadow", environment: true, resources.Baked);
        _list = new SceneList(device, kit.FrameGroup, resources, _lights.Layout);

        // The first entry is mirror.frag, which every surface shader without a mirror part draws with.
        _pipelines.Add(_list.Make(Description(_gpu.CreateShader("mirror.vert"), _gpu.CreateShader("mirror.frag"), MirrorVertices)));
    }

    /// <summary>
    /// Makes the pipelines a surface shader's <paramref name="mirror"/> part draws with, or gives mirror.frag's when it
    /// has none, for <see cref="Add"/> once the G-buffer has taken the shader. <paramref name="name"/> is the compiled
    /// file the part came from, for live shader reload. Throws when the part can't be used.
    /// </summary>
    public PipelineVariants Make(byte[]? mirror, string? name, bool movesVertices)
    {
        if (mirror is null)
        {
            return _pipelines[0];
        }

        if (movesVertices)
        {
            throw new ArgumentException("A surface shader with a vertex part can't have a mirror part.", nameof(mirror));
        }

        bool channels = SceneDraws.ReadsChannels(ShaderLayout.FromSpirv(mirror).HighestInput);
        var vertex = channels
            ? _surfaceChannels ??= _gpu.CreateShader("mirror_surface_channels.vert")
            : _surfacePlain ??= _gpu.CreateShader("mirror_surface.vert");
        var fragment = _gpu.CreateShader(mirror, ShaderStages.Fragment, name);
        return _list.Make(Description(vertex, fragment, channels ? SceneDraws.ChannelVertices : SceneDraws.Vertices));
    }

    /// <summary>Numbers what <see cref="Make"/> gave as the next surface shader's.</summary>
    public void Add(PipelineVariants made) => _pipelines.Add(made);

    // The picture's two layers, both HDR.
    private static readonly ColorTargetState[] Layers = [new(GBuffer.HdrFormat), new(GBuffer.HdrFormat)];

    // A mirror pipeline: into the picture's layers, with reversed-Z depth, written.
    private static RenderPipelineDescription Description(ShaderId vertex, ShaderId fragment, VertexLayout[] vertices)
    {
        return new RenderPipelineDescription
        {
            VertexShader = vertex,
            FragmentShader = fragment,
            Targets = Layers,
            Vertices = vertices,
            Depth = new DepthState(GpuFormat.Depth32Float, CompareFunction.Greater, Write: true),
        };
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
