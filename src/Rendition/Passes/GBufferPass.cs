using Rendition.Gpu;
using Rendition.Vulkan;

namespace Rendition.Passes;

/// <summary>Writes surface properties for every visible pixel. No lighting happens here.</summary>
internal sealed class GBufferPass : IDisposable
{
    private readonly ResourceTable _resources;
    private readonly SceneList _list;
    private readonly GpuDevice _gpu;
    private readonly List<PipelineVariants> _pipelines = [];
    internal static readonly GpuFormat[] ColorFormats =
    [
        GBuffer.BaseColorFormat, GBuffer.NormalFormat, GBuffer.EmissiveFormat, GBuffer.MotionFormat,
        GBuffer.BakedFormat, GBuffer.MaskFormat, GBuffer.ReflectionSourceFormat,
    ];

    private static readonly ColorTargetState[] Targets = [.. ColorFormats.Select(format => new ColorTargetState(format))];
    // gbuffer.vert, and gbuffer_channels.vert for surface shaders that read a mesh's channels.
    // And gbuffer.frag, the standard surface shader.
    private readonly (ShaderId Plain, ShaderId Channels, ShaderId Fragment) _gbuffer;

    private readonly List<PipelineVariants> _solids = [];
    private readonly List<PipelineVariants> _shown = [];
    private readonly List<PipelineVariants> _depthOnly = [];
    private readonly DepthFirst _depthFirst;

    // The lightmap pages, at group 2 where there is no bindless table: there the pages are layers of two arrays, not
    // slots of the table, which the loaded bake shows through ResourceTable.Baked. Made again when that changes. Unmade on
    // Vulkan, whose pipelines have no group 2.
    private (BindGroupId Group, int Version) _lightmapPages;

    public GBufferPass(GpuDevice device, GroupLayoutId frame, ResourceTable resources)
    {
        _resources = resources;
        _gpu = device;
        _list = new SceneList(device, frame, resources);
        _gbuffer = (_gpu.CreateShader("gbuffer.vert"), _gpu.CreateShader("gbuffer_channels.vert"), _gpu.CreateShader("gbuffer.frag"));

        // Depth alone: no fragment shader, and nothing written to the colour targets.
        Span<ColorTargetState> noColor = stackalloc ColorTargetState[Targets.Length];
        for (int i = 0; i < noColor.Length; i++)
        {
            noColor[i] = Targets[i] with { Writes = ColorWrites.None };
        }

        _depthOnly.Add(_list.Make(Description(default, noColor)));
        _depthFirst = new DepthFirst(_depthOnly, _shown);

        // The first entry is the standard shader, which materials use by default.
        AddShader(null);
    }

    public int ShaderCount => _pipelines.Count;

    /// <summary>The frame's grass, whose blades are drawn after the solid things and before the decals, or none.</summary>
    public GrassStage? Grass { get; set; }

    /// <summary>
    /// Adds a surface shader. No code means the standard one. The name is the compiled file the code came from, such
    /// as <c>terrain.frag</c>, for live shader reload to read again. <paramref name="vertex"/> moves the vertices.
    /// </summary>
    public SurfaceShaderHandle AddShader(byte[]? code, string? name = null, SurfaceVertexCode? vertex = null)
    {
        var fragment = code is null ? _gbuffer.Fragment : _gpu.CreateShader(code, ShaderStages.Fragment, name);
        bool channels = code is not null && SceneDraws.ReadsChannels(ShaderLayout.FromSpirv(code).HighestInput);
        var moving = default(ShaderId);
        if (vertex is not null)
        {
            moving = _gpu.CreateShader(channels ? vertex.Channels : vertex.Plain, ShaderStages.Vertex,
                SurfaceVertexNames.For(name, channels ? SurfaceVertexNames.Channels : SurfaceVertexNames.Plain));
        }

        var description = Description(fragment, Targets, channels);
        if (vertex is not null)
        {
            description = description with { VertexShader = moving };
        }

        _pipelines.Add(_list.Make(description));

        // The same shader without its cut-outs, for materials with no holes, so hidden pixels are skipped unshaded.
        ReadOnlySpan<uint> solid = [0];
        _solids.Add(_list.Make(description with { Overrides = solid }));

        // And once more for when their depth is drawn first, to shade only the pixels that show.
        _shown.Add(_list.Make(description with
        {
            Overrides = solid,
            Depth = new DepthState(GpuFormat.Depth32Float, CompareFunction.Equal, Write: false),
        }));
        return new SurfaceShaderHandle(_pipelines.Count - 1) { ReadsChannels = channels, MovesVertices = vertex is not null };
    }

    // A G-buffer pipeline: the scene's vertices, with their channels for a shader that reads them, reversed-Z depth,
    // written, and the given fragment shader, or none.
    private RenderPipelineDescription Description(ShaderId fragment, ReadOnlySpan<ColorTargetState> targets, bool channels = false) => new()
    {
        VertexShader = channels ? _gbuffer.Channels : _gbuffer.Plain,
        FragmentShader = fragment,
        Targets = targets,
        Vertices = channels ? SceneDraws.ChannelVertices : SceneDraws.Vertices,
        Depth = new DepthState(GpuFormat.Depth32Float, CompareFunction.Greater, Write: true),
    };

    /// <summary>
    /// Draws the solid things into <paramref name="targets"/>. Given the camera as <paramref name="depthFirst"/>,
    /// draws whose triangles are large in its view have their depth drawn first; see <see cref="DepthFirst"/>.
    /// <paramref name="pass"/> is <see cref="ScenePass.Opaque"/> for all of them, <see cref="ScenePass.OpaqueTakingDecals"/>
    /// for those the decals then lay on, or <see cref="ScenePass.OpaqueAfterDecals"/> for the rest, drawn over what the
    /// first round and the decals left in the targets, so where they stand in front of a decal they cover it.
    /// </summary>
    public void Record(
        CommandList list, GBuffer targets, BindGroupId frameSet, in SceneGeometry scene, ScenePass pass = ScenePass.Opaque,
        DetailView? depthFirst = null)
    {
        if (depthFirst is { } view)
        {
            _depthFirst.Aim(view, (float)targets.Extent.Width * targets.Extent.Height);
        }

        GBufferTargets.Begin(list, targets, clear: pass != ScenePass.OpaqueAfterDecals);
        RecordBegun(list, frameSet, scene, new SceneDrawOptions(pass) { DepthFirst = depthFirst is null ? null : _depthFirst });
        if (pass != ScenePass.OpaqueAfterDecals)
        {
            Grass?.RecordBlades(list, frameSet, targets);
        }
    }

    /// <summary>
    /// Draws the solid things into the pass the caller has begun over targets in the G-buffer's formats, with the frame
    /// group and the baked pages, and ends it. <paramref name="frameSet"/> is a frame group whose uniforms hold that
    /// pass's camera.
    /// </summary>
    public void RecordBegun(CommandList list, BindGroupId frameSet, in SceneGeometry scene, in SceneDrawOptions options)
    {
        var into = _list.Begin(list);
        into.Commands.SetBindGroup(0, frameSet);
        if (_resources.Baked is { } baked)
        {
            if (baked.Outdated(ref _lightmapPages))
            {
                _lightmapPages.Group = _gpu.CreateBindGroup(default(GroupLayoutId), baked.Pages());
            }

            into.Commands.SetBindGroup(2, _lightmapPages.Group);
        }

        SceneDraws.Record(into, new ScenePipelines(_pipelines, _resources) { Solids = _solids }, scene, options);
        into.Commands.EndPass();
    }

    public void Dispose()
    {
        if (_lightmapPages.Group.Value != 0)
        {
            _gpu.Destroy(_lightmapPages.Group);
        }

        _list.Dispose();
    }
}
