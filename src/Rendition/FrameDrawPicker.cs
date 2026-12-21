using System.Numerics;
using Rendition.Passes;

namespace Rendition;

/// <summary>
/// Picks what each view of a frame draws: leaves out what it can't see, and swaps in simpler models where nobody will
/// notice. Keeps the camera's picked draws, and the chunk each is relit as, for the frame's recording.
/// </summary>
internal sealed class FrameDrawPicker(FrameParts parts, FrameBakes bakes, RendererStats stats)
{
    // How far a simpler model may stray from the camera's view. Shadows, which are soft, afford more.
    private const float CameraDetailError = 1f;

    private readonly PickedDraws _camera = new();

    // What every view needs of each draw this frame, measured once by Casters before any view picks.
    private readonly DrawBalls _balls = new();
    private readonly Func<MaterialHandle, bool> _castsNoShadow =
        material => (parts.SceneStores.Resources.Materials[material].Flags & MaterialFlags.NoShadows) != 0;

    // The camera's view as Select made it, which decides whose depth the G-buffer pass draws first.
    private DetailView _cameraView;

    /// <summary>The placed chunk each camera draw is relit as, -1 for none. Only filled on frames that relight a chunk.</summary>
    public int[] CameraChunks => _camera.Chunks;

    /// <summary>The camera's view of this frame, which decides what it can see.</summary>
    public DetailView CameraView => _cameraView;

    /// <summary>The camera's view, whose depth the G-buffer pass draws first, or null when that is left out.</summary>
    public DetailView? DepthFirstView => parts.SceneStores.Switches.Off.HasFlag(RenderEffects.DepthFirst) ? null : _cameraView;

    /// <summary>The camera's first <paramref name="count"/> picked draws.</summary>
    public ReadOnlySpan<DrawItem> CameraDraws(int count) => _camera.Items[..count];

    /// <summary>
    /// Measures the frame's draws, which <see cref="Select"/> and <see cref="SelectTiles"/> then go by, and returns the
    /// world-space ball round each draw that casts a shadow, for fitting the sun's shadows to them.
    /// </summary>
    public ReadOnlySpan<Vector4> Casters(ReadOnlySpan<DrawItem> draws)
    {
        var stores = parts.SceneStores;
        _balls.Measure(draws, stores.Meshes.DetailSlots, stores.Switches.WindReach, stores.Switches.FadeRules, _castsNoShadow);
        return _balls.Casters;
    }

    /// <summary>
    /// Leaves out what each pass can't see, and swaps in simpler models where nobody will notice. After
    /// <see cref="Casters"/>, with the same draws.
    /// </summary>
    public (int Camera, int Shadows) Select(
        in FrameView view, (Matrix4x4 ViewProjection, int SceneHeight, Occluders? Occluders, HiddenMarks? Marks) seen, ReadOnlySpan<DrawItem> draws, bool castsShadow)
    {
        var (switches, settings) = (parts.SceneStores.Switches, parts.SceneStores.Settings);
        var sunShadows = parts.SceneLighting.SunShadows;
        var (pixelsAtOneUnit, pixelsPerUnit) = Projection.PixelScale(view.Projection, seen.SceneHeight);
        var camera = new DetailView(seen.ViewProjection, view.CameraPosition, pixelsAtOneUnit, pixelsPerUnit,
            switches.DetailError(CameraDetailError, settings.MeshDetailScale), cull: switches.Culls)
        {
            Layers = view.Extras.CameraLayers,
            Marks = seen.Marks,
            Occluders = seen.Occluders,
            SmallestPixels = switches.SmallestPixels,
        };
        _cameraView = camera;
        int cameraCount = _camera.Pick(camera, draws, _balls, bakes.Relight);
        int shadowCount = sunShadows.Select(view, draws, castsShadow ? _balls : null, settings.MeshDetailScale);
        if (settings.MeasureGpu)
        {
            stats.DrawnTriangles = (DrawSelection.Triangles(_camera.Items), sunShadows.Triangles());
            var left = _balls.Keeps.Counts;
            stats.LeftOut = left with { TooSmall = left.TooSmall + _camera.LeftOut.TooSmall, Hidden = _camera.LeftOut.Hidden };
        }

        return (cameraCount, shadowCount);
    }

    /// <summary>
    /// Picks what the planar reflection's <paramref name="mirror"/> sees into <paramref name="into"/>, which needs room
    /// for two of each draw, with models as simple as the camera's would be in a picture <paramref name="height"/>
    /// pixels high through <paramref name="projection"/>. After <see cref="Casters"/>, with the same draws.
    /// </summary>
    public int SelectMirror(in MirrorView mirror, in Matrix4x4 projection, int height, ReadOnlySpan<DrawItem> draws, DrawItem[] into)
    {
        var (switches, settings) = (parts.SceneStores.Switches, parts.SceneStores.Settings);
        var (pixelsAtOneUnit, pixelsPerUnit) = Projection.PixelScale(projection, height);
        var view = new DetailView(mirror.ViewProjection, mirror.Eye, pixelsAtOneUnit, pixelsPerUnit,
            switches.DetailError(CameraDetailError, settings.MeshDetailScale), cull: switches.Culls) { SmallestPixels = switches.SmallestPixels };
        return DrawSelection.Select(view, draws, _balls, into);
    }

    /// <summary>
    /// Picks what the capture from above sees through <paramref name="camera"/> into <paramref name="into"/>, which
    /// needs room for two of each draw: the draws whose material is marked for it, with models as simple as a picture
    /// <paramref name="height"/> pixels high allows. After <see cref="Casters"/>, with the same draws.
    /// </summary>
    public int SelectOverhead(in OverheadCamera camera, int height, ReadOnlySpan<DrawItem> draws, DrawItem[] into)
    {
        var (switches, settings) = (parts.SceneStores.Switches, parts.SceneStores.Settings);
        var (pixelsAtOneUnit, pixelsPerUnit) = Projection.PixelScale(camera.Projection, height);
        var view = new DetailView(camera.ViewProjection, camera.Eye, pixelsAtOneUnit, pixelsPerUnit,
            switches.DetailError(CameraDetailError, settings.MeshDetailScale), far: true, cull: switches.Culls) { SmallestPixels = switches.SmallestPixels };
        return Keep(into.AsSpan(0, DrawSelection.Select(view, draws, _balls, into)), MaterialFlags.OverheadSource);
    }

    /// <summary>Keeps the draws whose material is a reflection source at the front of <paramref name="draws"/>, in order, and returns how many.</summary>
    internal int KeepReflectionSources(Span<DrawItem> draws) => Keep(draws, MaterialFlags.ReflectionSource);

    // Keeps the draws whose material has the flag at the front of draws, in order, and returns how many.
    private int Keep(Span<DrawItem> draws, MaterialFlags flag)
    {
        var materials = parts.SceneStores.Resources.Materials;
        int count = 0;
        foreach (var draw in draws)
        {
            if ((materials[draw.Material].Flags & flag) != 0)
            {
                draws[count++] = draw;
            }
        }

        return count;
    }

    /// <summary>
    /// Picks what each point and spot light's shadow tile draws, after <see cref="Select"/>, and returns how many draws
    /// there are in all. While the GPU is measured, the tiles' triangles join the shadows' and the tiles drawn and kept
    /// are counted. <paramref name="still"/> are the shaders whose vertex parts the frame holds still.
    /// </summary>
    public int SelectTiles(ReadOnlySpan<DrawItem> draws, ReadOnlySpan<SurfaceShaderHandle> still = default)
    {
        var (shadows, settings) = (parts.SceneLighting.LocalLightShadows, parts.SceneStores.Settings);
        int count = shadows.Select(draws, _balls, settings.MeshDetailScale, still);
        if (settings.MeasureGpu)
        {
            stats.DrawnTriangles = (stats.DrawnTriangles.Camera, stats.DrawnTriangles.Shadows + DrawSelection.Triangles(shadows.Tiles.Drawn));
        }

        stats.ShadowTiles = settings.MeasureGpu ? shadows.Tiles.Counts : default;
        return count;
    }

    /// <summary>
    /// Picks what a picture camera sees into <paramref name="into"/>, with models as simple as its picture,
    /// <paramref name="height"/> pixels high, allows. After <see cref="Casters"/>, with the same draws.
    /// </summary>
    public int SelectPicture(in PictureCamera camera, int height, ReadOnlySpan<DrawItem> draws, PickedDraws into)
    {
        var (switches, settings) = (parts.SceneStores.Switches, parts.SceneStores.Settings);
        var (pixelsAtOneUnit, pixelsPerUnit) = Projection.PixelScale(camera.Projection, height);
        var view = new DetailView(camera.View * camera.Projection, camera.CameraPosition, pixelsAtOneUnit, pixelsPerUnit,
            switches.DetailError(CameraDetailError, settings.MeshDetailScale), cull: switches.Culls)
        {
            Layers = camera.Layers,
            SmallestPixels = switches.SmallestPixels,
        };
        return into.Pick(view, draws, _balls, bakes.Relight);
    }
}
