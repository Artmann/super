namespace Rendition;

/// <summary>
/// The parts of the occlusion trace, which a frame keeps or leaves out of the pipeline it traces with. Each is a
/// specialization constant in Shaders/ao_cuts.glsl, whose ids follow the bits here.
/// </summary>
[Flags]
internal enum OcclusionParts : uint
{
    None = 0,
    Bounce = 1u << 0,
    Overhead = 1u << 1,
    All = (1u << 2) - 1,
}

/// <summary>
/// Which parts of the occlusion trace a frame builds in. A part is left out only where the frame's switched-off effects
/// already leave it nothing to do, so the pipeline without it traces exactly as the one with it.
/// </summary>
internal static class OcclusionCuts
{
    /// <summary>How many parts there are, one specialization constant each.</summary>
    public const int Count = 2;

    /// <summary>
    /// The parts a frame that leaves out <paramref name="off"/> needs: the bounce goes without
    /// <see cref="RenderEffects.ScreenBounce"/>, and the shade under what stands overhead without
    /// <see cref="RenderEffects.SunShadows"/>, which leaves no sun shadow map to look in.
    /// </summary>
    public static OcclusionParts Kept(RenderEffects off)
    {
        var kept = OcclusionParts.All;
        ShaderParts.Cut(ref kept, OcclusionParts.Bounce, off.HasFlag(RenderEffects.ScreenBounce));
        ShaderParts.Cut(ref kept, OcclusionParts.Overhead, off.HasFlag(RenderEffects.SunShadows));
        return kept;
    }

    /// <summary>The specialization constants for <paramref name="kept"/>: 1 for a part kept and 0 for one left out, by id.</summary>
    public static uint[] Constants(OcclusionParts kept) => ShaderParts.Constants((uint)kept, Count);
}
