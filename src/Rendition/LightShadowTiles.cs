using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// The point and spot lights' shadow tiles in the atlas: what each tile draws, which tiles a frame draws again, and
/// their recording. A tile whose light and casters stand still keeps the depths an earlier frame drew.
/// </summary>
internal sealed class LightShadowTiles(
    ShadowPass pass, FrameSwitches switches, (MeshStore Meshes, ShadowWorld World, MaterialTable Materials) casters)
{
    // How far a simpler model may stray in a shadow. Shadows are soft, so they can afford more than the camera.
    private const float ShadowDetailError = 2f;

    // Which tiles this frame draws, and what the others were last drawn with, so a tile whose light and casters stand
    // still keeps its depths.
    private readonly ShadowPass.TileDraws[] _ranges = new ShadowPass.TileDraws[LocalLights.MaxTiles];
    private readonly ShadowTileCache _cache = new();
    private readonly NearDraws _near = new();
    private readonly Func<MaterialHandle, bool> _castsNone =
        material => (casters.Materials[material].Flags & (MaterialFlags.NoLightShadows | MaterialFlags.NoShadows)) != 0;
    private readonly Func<MaterialHandle, int> _shapeOf = material => casters.Materials[material].ShadowShape;
    private readonly MovingShaders _moving = new(material => casters.Materials[material]);
    private DrawItem[] _draws = [];
    private int _drawCount;
    private int _tileCount;

    /// <summary>How many tiles the last frame drew, and how many it kept as earlier frames drew them.</summary>
    public (int Drawn, int Kept) Counts { get; private set; }

    /// <summary>The draws of the tiles the last frame draws again, one tile after another.</summary>
    public ReadOnlySpan<DrawItem> Drawn => _draws.AsSpan(0, _drawCount);

    /// <summary>
    /// Starts a frame with <paramref name="still"/>, the shaders whose vertex parts it holds still
    /// (<see cref="FrameShaderInputs.Still"/>), whose casters keep their tiles as casters that don't move do.
    /// </summary>
    public void Hold(ReadOnlySpan<SurfaceShaderHandle> still) => _moving.Hold(still);

    /// <summary>
    /// Picks what each tile can see, one tile after another, into <see cref="Drawn"/>. A tile the atlas still holds as
    /// it would be drawn is left out, with no draws. <paramref name="measured"/> is of <paramref name="draws"/>. Touches
    /// nothing else the frame uses, so another core can do it.
    /// </summary>
    public void Select(ReadOnlySpan<ShadowView> tiles, ReadOnlySpan<DrawItem> draws, DrawBalls measured, float meshDetailScale)
    {
        int total = 0;
        int drawn = 0;
        if (!tiles.IsEmpty)
        {
            _near.Begin(draws, _castsNone);
        }

        _cache.Begin(casters.World.Version);
        for (int tile = 0; tile < tiles.Length; tile++)
        {
            if (_draws.Length < total + draws.Length * 2)
            {
                Array.Resize(ref _draws, Math.Max(_draws.Length * 2, total + draws.Length * 2));
            }

            ref readonly var view = ref tiles[tile];
            var shadow = new DetailView(
                view.Matrix, view.Eye, view.PixelsAtOneUnit, 0f, switches.DetailError(ShadowDetailError, meshDetailScale), far: true, cull: switches.Culls)
            {
                SmallestPixels = switches.SmallestPixels,
                TestBoxes = true,
                Shadow = true,
            };
            int count = DrawSelection.SelectAmong(shadow, _near.Of(view, measured, switches.Culls), draws, measured, _draws.AsSpan(total));
            bool redraw = _cache.NeedsDrawing(view, _draws.AsSpan(total, count), switches.WindReach, _shapeOf, _moving.Moves);
            _ranges[tile] = new ShadowPass.TileDraws(total, redraw ? count : 0, redraw);
            total += _ranges[tile].Count;
            drawn += redraw ? 1 : 0;
        }

        _cache.End();
        _tileCount = tiles.Length;
        _drawCount = total;
        Counts = (drawn, tiles.Length - drawn);
    }

    /// <summary>Has every tile drawn again, for an atlas made anew.</summary>
    public void Forget() => _cache.Forget();

    /// <summary>
    /// Draws the tiles that need it into the atlas. Tiles that weren't drawn keep their depths from earlier frames, so
    /// the atlas keeps its contents from frame to frame, resting ready to read between them. On its first frame it has
    /// none, and the cache remembers no tile, so every tile is drawn.
    /// </summary>
    public void Record(CommandList list, BindGroupId frameSet, ReadOnlySpan<ShadowView> tiles, InstanceBuffer instances)
    {
        var ranges = _ranges.AsSpan(0, _tileCount);
        if (ShadowPass.AnyRedrawn(ranges))
        {
            pass.RecordTiles(list, frameSet, tiles, ranges,
                new SceneGeometry(_draws, casters.Meshes.MeshSlots, casters.Meshes.DetailSlots, instances));
        }
    }
}
