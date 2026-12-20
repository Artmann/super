using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// The parts of the lighting pass, which a frame keeps or leaves out of the pipeline it lights with. Each is a
/// specialization constant in Shaders/lighting_cuts.glsl, whose ids follow the bits here.
/// </summary>
[Flags]
internal enum LightingParts : uint
{
    None = 0,
    SunShadows = 1u << 0,
    ContactShadows = 1u << 1,
    LocalLights = 1u << 2,
    LightShadows = 1u << 3,
    AmbientOcclusion = 1u << 4,
    Specular = 1u << 5,
    MultiscatterSpecular = 1u << 6,
    ScreenReflections = 1u << 7,
    PlanarReflections = 1u << 8,
    Subsurface = 1u << 9,
    Toon = 1u << 10,
    Outlines = 1u << 11,
    Fog = 1u << 12,
    Haze = 1u << 13,
    Air = 1u << 14,
    Clouds = 1u << 15,
    Underwater = 1u << 16,
    SoftShadows = 1u << 17,
    SharedLocalLights = 1u << 18,
    All = (1u << 19) - 1,
}

/// <summary>
/// Which parts of the lighting pass a frame builds in. The shader branches on every part as it runs, but a branch never
/// taken still costs the GPU the registers it would need, and fewer pixels are lit at once. So a part is left out where
/// the frame's switched-off effects, or the live materials, leave it nothing to do: only there, so the pipeline without
/// it lights exactly as the one with it.
/// </summary>
internal static class LightingCuts
{
    /// <summary>How many parts there are, one specialization constant each.</summary>
    public const int Count = 19;

    /// <summary>
    /// The parts a frame that leaves out <paramref name="off"/> needs, with materials that have
    /// <paramref name="looks"/>. Subsurface, toon and outlines are kept only while a live material has them. The
    /// shared sums of the local lights stay kept here: <see cref="LightingStage"/> cuts them for a view whose targets
    /// hold none.
    /// </summary>
    public static LightingParts Kept(RenderEffects off, MaterialLooks looks)
    {
        var kept = LightingParts.All;
        Cut(ref kept, LightingParts.SunShadows, off.HasFlag(RenderEffects.SunShadows));
        Cut(ref kept, LightingParts.ContactShadows, off.HasFlag(RenderEffects.ContactShadows));
        Cut(ref kept, LightingParts.LocalLights, off.HasFlag(RenderEffects.LocalLights));
        Cut(ref kept, LightingParts.LightShadows, off.HasFlag(RenderEffects.LightShadows));
        Cut(ref kept, LightingParts.AmbientOcclusion, off.HasFlag(RenderEffects.AmbientOcclusion));
        Cut(ref kept, LightingParts.Specular, off.HasFlag(RenderEffects.Specular));
        Cut(ref kept, LightingParts.MultiscatterSpecular, off.HasFlag(RenderEffects.MultiscatterSpecular));
        Cut(ref kept, LightingParts.ScreenReflections, off.HasFlag(RenderEffects.Reflections));
        Cut(ref kept, LightingParts.PlanarReflections, off.HasFlag(RenderEffects.PlanarReflections));
        Cut(ref kept, LightingParts.Subsurface, off.HasFlag(RenderEffects.Subsurface) || !looks.HasFlag(MaterialLooks.Subsurface));
        Cut(ref kept, LightingParts.Toon, !looks.HasFlag(MaterialLooks.Toon));
        Cut(ref kept, LightingParts.Outlines, !looks.HasFlag(MaterialLooks.Outline));
        // The height fog and the volumetric fog are both read through fogInFront, so it goes only with both.
        Cut(ref kept, LightingParts.Fog, off.HasFlag(RenderEffects.Fog) && off.HasFlag(RenderEffects.VolumetricFog));
        Cut(ref kept, LightingParts.Haze, off.HasFlag(RenderEffects.Haze));
        Cut(ref kept, LightingParts.Air, off.HasFlag(RenderEffects.AerialPerspective));
        Cut(ref kept, LightingParts.Clouds, off.HasFlag(RenderEffects.Clouds));
        Cut(ref kept, LightingParts.Underwater, off.HasFlag(RenderEffects.Underwater));
        // The one part that changes the look when cut: the shadows take the fixed filter instead.
        Cut(ref kept, LightingParts.SoftShadows, off.HasFlag(RenderEffects.SoftShadows));
        return kept;
    }

    /// <summary>
    /// The parts glass of the plain kind (Shaders/transparent.frag) is built with for a frame that leaves out
    /// <paramref name="off"/>. It has only the local lights, specular light, multiscatter, fog and air of them; every
    /// other part stays kept, so frames that differ only there share one pipeline.
    /// </summary>
    public static LightingParts ForGlass(RenderEffects off) => Within(off,
        LightingParts.LocalLights | LightingParts.Specular | LightingParts.MultiscatterSpecular | LightingParts.Fog | LightingParts.Air);

    /// <summary>
    /// The parts particles (Shaders/particle.frag) are built with for a frame that leaves out <paramref name="off"/>:
    /// the local lights, the view from under water, fog, haze and air, with every other part kept.
    /// </summary>
    public static LightingParts ForParticles(RenderEffects off) => Within(off,
        LightingParts.LocalLights | LightingParts.Underwater | LightingParts.Fog | LightingParts.Haze | LightingParts.Air);

    /// <summary>The specialization constants for <paramref name="kept"/>: 1 for a part kept and 0 for one left out, by id.</summary>
    public static uint[] Constants(LightingParts kept) => ShaderParts.Constants((uint)kept, Count);

    // The parts a frame that leaves out off keeps of those a shader has, with every part it hasn't kept.
    private static LightingParts Within(RenderEffects off, LightingParts has) => Kept(off, MaterialLooks.None) | (LightingParts.All & ~has);

    private static void Cut(ref LightingParts kept, LightingParts part, bool cut) => ShaderParts.Cut(ref kept, part, cut);
}
