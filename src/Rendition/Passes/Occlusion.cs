using System.Numerics;

namespace Rendition.Passes;

/// <summary>Packs the ambient occlusion and screen bounce settings for the frame block.</summary>
internal static class Occlusion
{
    /// <summary>
    /// x: how far a point looks for surfaces that hide the sky, in metres; y: how dark they make it; z: how strong the
    /// bounce from the screen is, 0 when it isn't found this frame; w: how far a point looks for surfaces that light
    /// it, in metres. The bounce is found by the occlusion pass from last frame's picture, so it needs both, and a
    /// probe's capture has no last frame.
    /// </summary>
    public static Vector4 Pack(in OcclusionSettings occlusion, in BounceSettings bounce, RenderEffects off, bool historyValid)
    {
        bool bouncing = historyValid && (off & (RenderEffects.AmbientOcclusion | RenderEffects.ScreenBounce)) == 0;
        return new(occlusion.Radius, occlusion.Strength, bouncing ? bounce.Strength : 0f, bounce.Radius);
    }

    /// <summary>
    /// How much of the occlusion the light of suns and lights that cast shadows takes, from 0 to 1, for the frame
    /// block's shadowSettings.y. 0 with the occlusion off, since nothing was found to take.
    /// </summary>
    public static float Direct(in OcclusionSettings occlusion, RenderEffects off) =>
        off.HasFlag(RenderEffects.AmbientOcclusion) || float.IsNaN(occlusion.Direct) ? 0f : Math.Clamp(occlusion.Direct, 0f, 1f);

    /// <summary>
    /// The power the shade is raised to, for the frame block's shadowSettings.z, kept within what the settings allow.
    /// 1, which leaves the shade as it is, for a value that isn't a number.
    /// </summary>
    public static float Contrast(in OcclusionSettings occlusion) =>
        float.IsNaN(occlusion.Contrast) ? 1f : Math.Clamp(occlusion.Contrast, OcclusionSettings.MinContrast, OcclusionSettings.MaxContrast);
}
