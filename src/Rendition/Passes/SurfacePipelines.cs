using System.Diagnostics.CodeAnalysis;
using Rendition.Gpu;
using Rendition.Vulkan;

namespace Rendition.Passes;

/// <summary>
/// One surface shader of the G-buffer: its fragment shader, whether it reads a mesh's channels, and the vertex shader
/// that moves its vertices, or none.
/// </summary>
internal readonly record struct SurfaceShader(ShaderId Fragment, bool Channels, ShaderId Moving);

/// <summary>
/// Every surface shader's G-buffer pipelines for one mix of the surface's parts, by shader: with cut-outs, without them
/// for materials with no holes, and without them again shading only at the depth drawn first.
/// </summary>
internal sealed class SurfaceSet(SurfaceParts kept, List<PipelineVariants> depthOnly)
{
    public SurfaceParts Kept { get; } = kept;

    public List<PipelineVariants> Shaded { get; } = [];

    public List<PipelineVariants> Solids { get; } = [];

    public DepthFirst DepthFirst { get; } = new(depthOnly, []);
}

/// <summary>
/// The G-buffer's pipelines: the one that draws depth alone, and every surface shader's for each mix of the surface's
/// parts the frames ask for (<see cref="SurfaceCuts"/>). A shader added later is built into every mix made so far. The
/// scene list destroys them all. With <c>lines</c> they draw each triangle's edges and nothing inside them, for the
/// wireframe debug view.
/// </summary>
internal sealed class SurfacePipelines
{
    private static readonly ColorTargetState[] Targets = [.. GBufferPass.ColorFormats.Select(format => new ColorTargetState(format))];

    private readonly SceneList _list;
    private readonly bool _lines;

    // gbuffer.vert, and gbuffer_channels.vert for surface shaders that read a mesh's channels.
    private readonly (ShaderId Plain, ShaderId Channels) _vertex;
    private readonly List<SurfaceShader> _shaders = [];
    private readonly List<PipelineVariants> _depthOnly = [];
    private readonly PartPipelines<SurfaceParts, SurfaceSet> _sets;

    public SurfacePipelines(SceneList list, (ShaderId Plain, ShaderId Channels) vertex, bool lines = false)
    {
        _list = list;
        _lines = lines;
        _vertex = vertex;

        // Depth alone: no fragment shader, and nothing written to the colour targets.
        Span<ColorTargetState> noColor = stackalloc ColorTargetState[Targets.Length];
        for (int i = 0; i < noColor.Length; i++)
        {
            noColor[i] = Targets[i] with { Writes = ColorWrites.None };
        }

        _depthOnly.Add(_list.Make(Description(default, noColor)));
        _sets = new(MakeSet, _ => { });

        // The mixes a game with nothing switched off draws with, so they are built while it loads.
        Use(SurfaceParts.All);
    }

    /// <summary>How many surface shaders there are.</summary>
    public int Count => _shaders.Count;

    /// <summary>The surface shaders, in the order they were added.</summary>
    public IReadOnlyList<SurfaceShader> Shaders => _shaders;

    /// <summary>The pipelines the next draws use, of the mix last given to <see cref="Use"/>.</summary>
    public SurfaceSet Current { get; private set; }

    /// <summary>
    /// Draws from here on with the pipelines built with <paramref name="kept"/>, built now if they haven't been. The same
    /// mix with baked light, or without it, is built beside it, so the first frame to name a baked area waits for none.
    /// </summary>
    [MemberNotNull(nameof(Current))]
    public void Use(SurfaceParts kept)
    {
        _sets.For(kept ^ SurfaceParts.BakedLight);
        Current = _sets.For(kept);
    }

    /// <summary>Adds a surface shader to every mix.</summary>
    public void Add(SurfaceShader shader)
    {
        _shaders.Add(shader);
        foreach (var set in _sets.Made)
        {
            Build(set, shader);
        }
    }

    private SurfaceSet MakeSet(SurfaceParts kept)
    {
        var set = new SurfaceSet(kept, _depthOnly);
        foreach (var shader in _shaders)
        {
            Build(set, shader);
        }

        return set;
    }

    private void Build(SurfaceSet set, SurfaceShader shader)
    {
        var description = Description(shader.Fragment, Targets, shader.Channels) with { Overrides = SurfaceCuts.Constants(set.Kept) };
        if (shader.Moving.Value != 0)
        {
            description = description with { VertexShader = shader.Moving };
        }

        set.Shaded.Add(_list.Make(description));

        // The same shader without its cut-outs, for materials with no holes, so hidden pixels are skipped unshaded.
        ReadOnlySpan<uint> solid = SurfaceCuts.Constants(set.Kept & ~SurfaceParts.CutOuts);
        set.Solids.Add(_list.Make(description with { Overrides = solid }));

        // And once more for when their depth is drawn first, to shade only the pixels that show.
        set.DepthFirst.Shown.Add(_list.Make(description with
        {
            Overrides = solid,
            Depth = new DepthState(GpuFormat.Depth32Float, CompareFunction.Equal, Write: false),
        }));
    }

    // A G-buffer pipeline: the scene's vertices, with their channels for a shader that reads them, reversed-Z depth,
    // written, and the given fragment shader, or none.
    private RenderPipelineDescription Description(ShaderId fragment, ReadOnlySpan<ColorTargetState> targets, bool channels = false) => new()
    {
        VertexShader = channels ? _vertex.Channels : _vertex.Plain,
        FragmentShader = fragment,
        Targets = targets,
        Vertices = channels ? SceneDraws.ChannelVertices : SceneDraws.Vertices,
        Depth = new DepthState(GpuFormat.Depth32Float, CompareFunction.Greater, Write: true),
        Lines = _lines,
    };
}
