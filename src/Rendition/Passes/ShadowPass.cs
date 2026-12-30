using System.Numerics;
using System.Runtime.InteropServices;
using Rendition.Gpu;
using Rendition.Vulkan;

namespace Rendition.Passes;

/// <summary>
/// Renders the scene's depth as seen from the shadow-casting light, once per cascade.
/// Each cascade covers three times the radius of the one before, in its own layer, and
/// is fitted to the next slice of what the camera sees.
/// Point and spot lights' shadows go into tiles of one shared atlas; see <see cref="LocalLights"/>.
/// </summary>
internal sealed unsafe class ShadowPass : IDisposable
{
    /// <summary>How many texels across each cascade's map is unless asked otherwise.</summary>
    public const int DefaultResolution = 2048;

    public const int MaxCascades = 4;
    public const float CascadeGrowth = 3f;

    /// <summary>The share of a map, at its edges, over which a cascade hands over to the next.</summary>
    public const float HandOver = 0.1f;

    /// <summary>The share of the furthest reach over which shadows fade out.</summary>
    public const float FadeShare = 0.15f;

    /// <summary>
    /// The furthest, in radii, that a caster can stretch a cascade towards the light. A caster further off casts no
    /// shadow into the cascade, so its shadow would end where the cascade does, a line that moves with the camera.
    /// 64 radii takes in a 100 m hill under a sun 10° up from a 10 m cascade. The depths lose about a ten-millionth of
    /// the reach to rounding, which at 64 radii is a fiftieth of the two texels a 4096 map lifts a point by.
    /// </summary>
    public const float MaxReach = 64f;

    private readonly GpuDevice _gpu;
    private readonly SceneList _list;
    private readonly ScenePipelines _scene;
    private readonly TileClear _clear;

    /// <summary>The cascades' maps, one layer each. Replaced when <see cref="Resize"/> changes the resolution.</summary>
    public RenderTarget Target { get; private set; }

    /// <summary>How many texels across each cascade's map is: 1024, 2048 or 4096.</summary>
    public int Resolution { get; private set; }

    /// <summary>Every point and spot light's shadow, each in its own square of it.</summary>
    public RenderTarget Atlas { get; private set; }

    public ShadowPass(GpuDevice device, GroupLayoutId frame, ResourceTable resources, int resolution)
    {
        var gpu = device;
        _gpu = gpu;
        Resolution = CheckResolution(resolution);
        _clear = new TileClear(gpu);
        // A stand-in until a frame says whether the sun casts shadows, and with how many cascades.
        Target = CreateDepth(1, 2);
        Atlas = CreateDepth(ShadowTileAtlas.FirstSize);

        _list = new SceneList(device, frame, resources);
        Casters = new CasterShaders(gpu, _list);
        _scene = new ScenePipelines(Casters.Shaded, resources) { Solids = Casters.Solid, OnlyMoving = true };
    }

    /// <summary>The casters' pipelines by surface shader, to add each new one to.</summary>
    public CasterShaders Casters { get; }

    /// <summary>
    /// The casters' pipelines by surface shader, as the G-buffer pass numbers them. Only a shader with a vertex part has
    /// its own; the rest repeat the first.
    /// </summary>
    internal sealed class CasterShaders
    {
        private readonly GpuDevice _gpu;
        private readonly SceneList _list;

        // shadow_surface.vert, and shadow_surface_channels.vert for shadow parts that read a mesh's channels, made when
        // the first shadow part needs them.
        private ShaderId? _surfacePlain;
        private ShaderId? _surfaceChannels;

        /// <summary>How every caster is tested against, and written to, a shadow map.</summary>
        public static readonly DepthState Depth = new(GpuFormat.Depth32Float, CompareFunction.Greater, Write: true);

        public CasterShaders(GpuDevice gpu, SceneList list)
        {
            _gpu = gpu;
            _list = list;
            Add(CreatePipelines(gpu, list, gpu.CreateShader("shadow.vert"), SceneDraws.Reading(0, 3, 4, 5)));
        }

        public List<PipelineVariants> Shaded { get; } = [];

        public List<PipelineVariants> Solid { get; } = [];

        /// <summary>
        /// Makes the pipelines of a surface shader, for <see cref="Add"/>: with a vertex part its casters move as it
        /// says, with a shadow part, the shader built with SURFACE_SHADOW, they cast no shadow where it discards, and
        /// without either they're drawn as any other.
        /// </summary>
        public (PipelineVariants Shaded, PipelineVariants Solid) Make(byte[]? vertex, byte[]? shadow, string? name)
        {
            if (shadow is not null)
            {
                return vertex is null
                    ? MakeCut(shadow, name)
                    : throw new ArgumentException("A surface shader with a vertex part can't have a shadow part.", nameof(shadow));
            }

            if (vertex is null)
            {
                return (Shaded[0], Solid[0]);
            }

            var moving = _gpu.CreateShader(vertex, ShaderStages.Vertex, SurfaceVertexNames.For(name, SurfaceVertexNames.Shadow));
            // Every attribute the shadow variant can read; each build keeps the ones its code does.
            return CreatePipelines(_gpu, _list, moving, SceneDraws.Reading(0, 1, 3, 4, 5, 6));
        }

        // A shadow part's pipelines. Its code decides every pixel, so a material without holes runs it too.
        private (PipelineVariants Shaded, PipelineVariants Solid) MakeCut(byte[] shadow, string? name)
        {
            bool channels = SceneDraws.ReadsChannels(ShaderLayout.FromSpirv(shadow).HighestInput);
            var vertex = channels
                ? _surfaceChannels ??= _gpu.CreateShader("shadow_surface_channels.vert")
                : _surfacePlain ??= _gpu.CreateShader("shadow_surface.vert");
            var fragment = _gpu.CreateShader(shadow, ShaderStages.Fragment, SurfaceShadowNames.For(name));
            var cut = _list.Make(new RenderPipelineDescription
            {
                VertexShader = vertex,
                FragmentShader = fragment,
                Targets = [],
                Vertices = channels ? SceneDraws.ChannelVertices : SceneDraws.Vertices,
                Depth = CasterShaders.Depth,
            });
            return (cut, cut);
        }

        /// <summary>Adds a surface shader's pipelines, in the order the G-buffer pass adds its own.</summary>
        public void Add((PipelineVariants Shaded, PipelineVariants Solid) made)
        {
            Shaded.Add(made.Shaded);
            Solid.Add(made.Solid);
        }
    }

    // The pipeline that clears the atlas's tiles.
    private sealed class TileClear(GpuDevice gpu) : IDisposable
    {
        private readonly PipelineId _clear = gpu.CreateRenderPipeline(new RenderPipelineDescription
        {
            VertexShader = gpu.CreateShader("depth_clear.vert"),
            Targets = [],
            Depth = new DepthState(GpuFormat.Depth32Float, CompareFunction.Always, Write: true),
        });

        /// <summary>
        /// Points the viewport and scissor at one tile and clears it to the far plane, by drawing depth_clear.vert over
        /// it: WebGPU has no way to clear part of a target.
        /// </summary>
        public void ClearTile(CommandList commands, in ShadowView view)
        {
            commands.SetViewport(view.X, view.Y, view.Size, view.Size);
            commands.SetScissor(view.X, view.Y, view.Size, view.Size);
            commands.SetPipeline(_clear);
            commands.Draw(3, 1, 0, 0);
        }

        public void Dispose() => gpu.Destroy(_clear);
    }

    // The casters' pipelines, culled and two-sided: one that runs shadow.frag for materials with holes, and one with no
    // fragment shader for the rest.
    private static (PipelineVariants Shaded, PipelineVariants Solid) CreatePipelines(
        GpuDevice gpu, SceneList list, ShaderId vertex, VertexLayout[] vertices)
    {
        var description = new RenderPipelineDescription
        {
            VertexShader = vertex,
            FragmentShader = gpu.CreateShader("shadow.frag"),
            Targets = [],
            Vertices = vertices,
            Depth = CasterShaders.Depth,
        };
        var shaded = list.Make(description);

        // Most materials have no holes, so nothing needs to run for their pixels.
        return (shaded, list.Make(description with { FragmentShader = default }));
    }

    /// <summary>The resolution given, when it's one a cascade's map can be: 1024, 2048 or 4096.</summary>
    public static int CheckResolution(int resolution) => resolution is 1024 or 2048 or 4096
        ? resolution
        : throw new ArgumentOutOfRangeException(nameof(resolution), resolution, "Shadow maps can be 1024, 2048 or 4096 texels across.");

    /// <summary>
    /// Replaces the cascades' maps with ones <paramref name="resolution"/> texels across. The caller
    /// waits for the GPU first and points every descriptor that reads <see cref="Target"/> at the new one.
    /// </summary>
    public void Resize(int resolution, int cascades = MaxCascades)
    {
        Resolution = CheckResolution(resolution);
        Target.Dispose();
        // The shaders read an array, which takes two layers.
        Target = CreateDepth(cascades == 0 ? 1 : Resolution, (uint)Math.Max(cascades, 2));
    }

    /// <summary>
    /// Replaces the atlas with an empty one <paramref name="size"/> texels across. As with <see cref="Resize"/>, the
    /// caller waits for the GPU first and points what reads <see cref="Atlas"/> at the new one, and draws every tile again.
    /// </summary>
    public void ResizeAtlas(int size)
    {
        Atlas.Dispose();
        Atlas = CreateDepth(size);
    }

    private RenderTarget CreateDepth(int size, uint layers = 1) =>
        new(_gpu, GBuffer.DepthFormat, new GpuExtent((uint)size, (uint)size), TextureUsage.RenderTarget, layers);

    /// <summary>Draws one cascade into its layer of the map, which the layer leaves ready to read.</summary>
    public void Record(CommandList list, BindGroupId frameSet, in SceneGeometry casters, int cascade) =>
        RecordInto(_list.Begin(list), frameSet, casters, Cascade(cascade),
            new SceneDrawOptions(ScenePass.Shadow) { Cascade = cascade });

    /// <summary>
    /// Draws the casters into a depth target of its own, through the matrix the options' cascade picks in shadow.vert:
    /// -1 for the light probes' sun map. The layer moves the target to drawing and leaves it ready to read.
    /// </summary>
    public void RecordInto(
        CommandList list, BindGroupId frameSet, in SceneGeometry casters, RenderTarget target, in SceneDrawOptions options) =>
        RecordInto(_list.Begin(list), frameSet, casters, target.Id, options);

    // Draws the casters into a depth view, cleared first to the reversed-Z far plane.
    private void RecordInto(SceneTarget into, BindGroupId frameSet, in SceneGeometry casters, ViewId target, in SceneDrawOptions options)
    {
        into.Commands.BeginRenderPass([], new DepthTarget(target, LoadOp.Clear, 0f, ReadOnly: false));
        into.Commands.SetBindGroup(0, frameSet);
        // A view that holds everything still, the light probes' sun map, draws moving casters where their meshes are.
        SceneDraws.Record(into, _scene with { AtRest = options.Still }, casters, options);
        into.Commands.EndPass();
    }

    /// <summary>The view of <paramref name="cascade"/>'s layer, for the grass's blades to draw over what <see cref="Record"/> left in it.</summary>
    public ViewId Cascade(int cascade) => Target.LayerIds[cascade];

    /// <summary>Which of a frame's draws belong to one atlas tile, and whether the tile is drawn again this frame.</summary>
    public readonly record struct TileDraws(int First, int Count, bool Redraw);

    /// <summary>Whether any tile is drawn again this frame, so the atlas needs a pass at all.</summary>
    public static bool AnyRedrawn(ReadOnlySpan<TileDraws> ranges)
    {
        foreach (ref readonly var range in ranges)
        {
            if (range.Redraw)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Clears and draws the tiles of the atlas that <paramref name="ranges"/> marks to redraw, in one pass, each
    /// through its own viewport, and leaves the rest of the atlas as it was. <paramref name="ranges"/> also says which
    /// of the <paramref name="casters"/> belong to each tile.
    /// </summary>
    public void RecordTiles(
        CommandList list, BindGroupId frameSet, ReadOnlySpan<ShadowView> tiles, ReadOnlySpan<TileDraws> ranges,
        in SceneGeometry casters)
    {
        var into = _list.Begin(list);
        var commands = into.Commands;
        // Loaded, so the tiles not drawn again keep what earlier frames drew.
        commands.BeginRenderPass([], new DepthTarget(Atlas.Id, LoadOp.Load, 0f, ReadOnly: false));
        commands.SetBindGroup(0, frameSet);
        for (int tile = 0; tile < tiles.Length; tile++)
        {
            var (first, count, redraw) = ranges[tile];
            if (!redraw)
            {
                continue;
            }

            _clear.ClearTile(commands, tiles[tile]);
            SceneDraws.Record(into, _scene, casters.Slice(first, count),
                new SceneDrawOptions(ScenePass.Shadow) { Cascade = MaxCascades + tile });
        }

        commands.EndPass();
    }

    public void Dispose()
    {
        _clear.Dispose();
        _list.Dispose();
        Target.Dispose();
        Atlas.Dispose();
    }
}
