namespace Rendition;

/// <summary>
/// Works out what a frame with nothing in its scene can leave out, such as a menu's or a loading screen's, whose
/// interface is drawn over a plain background. The picture is the same without them.
/// </summary>
internal static class EmptyScene
{
    /// <summary>The effects that show only on surfaces.</summary>
    private const RenderEffects OnSurfaces = RenderEffects.AmbientOcclusion | RenderEffects.ScreenBounce | RenderEffects.Reflections;

    /// <summary>The effects that change nothing on a background of one colour.</summary>
    private const RenderEffects OnPictures = RenderEffects.AntiAliasing | RenderEffects.MotionBlur;

    /// <summary>
    /// Whether the frame draws nothing in the world, for any camera: no draws, particles, decals, grass, lines, grids,
    /// fog or water. Its sky and its overlay don't count, nor does the game's own compute.
    /// </summary>
    public static bool Is(in FrameView view, FrameDrawList draws)
    {
        var extras = view.Extras;
        bool drawn = !draws.All.IsEmpty || !extras.ShaderInputs.Placed.IsEmpty || !extras.Particles.IsEmpty || !extras.Simulated.IsEmpty
            || !extras.Decals.IsEmpty || !extras.Grass.IsEmpty || !extras.Lines.IsEmpty || !extras.GridOverlays.IsEmpty;
        return !drawn && !HasAir(view) && !HasOtherPictures(view);
    }

    /// <summary>
    /// The effects a frame whose scene <see cref="Is"/> empty leaves out. Anti-aliasing and motion blur stay for a sky,
    /// which has detail, for a light, whose lens flare fades by them, and while anti-aliasing <paramref name="upscales"/>, as the
    /// targets have other sizes without it.
    /// </summary>
    public static RenderEffects Off(in FrameView view, bool upscales) =>
        upscales || view.Environment.ShowAsBackground || !view.Lights.IsEmpty || !view.LocalLights.IsEmpty
            ? OnSurfaces
            : OnSurfaces | OnPictures;

    // Fog and water show with nothing in them, and the light probes light the fog.
    private static bool HasAir(in FrameView view) =>
        view.Weather.Fog.Density > 0f || !view.Extras.FogVolumes.IsEmpty || view.Weather.Water.Absorption != default;

    private static bool HasOtherPictures(in FrameView view) =>
        !view.Extras.Pictures.IsEmpty || view.Extras.OverheadCapture is not null || view.Picture.Split is not null
        || view.Picture.DebugView != DebugView.None;
}
