namespace Rendition;

/// <summary>
/// The parts of the tonemap pass, which a frame keeps or leaves out of the pipeline it tonemaps with. Each is a
/// specialization constant in Shaders/tonemap_cuts.glsl, whose ids follow the bits here.
/// </summary>
[Flags]
internal enum TonemapParts : uint
{
    None = 0,
    Aberration = 1u << 0,
    SpeedBlur = 1u << 1,
    Soften = 1u << 2,
    All = (1u << 3) - 1,
}

/// <summary>
/// Which parts of the tonemap pass a frame builds in. A part is left out only where the frame's screen effects already
/// leave it nothing to do, so the pipeline without it tonemaps exactly as the one with it.
/// </summary>
internal static class TonemapCuts
{
    /// <summary>How many parts there are, one specialization constant each.</summary>
    public const int Count = 3;

    /// <summary>
    /// The parts a frame showing <paramref name="screen"/> needs, with the switched-off effects already taken out: each
    /// goes unless its amount is above none, which is when the shader runs it.
    /// </summary>
    public static TonemapParts Kept(in ScreenEffects screen)
    {
        var kept = TonemapParts.All;
        ShaderParts.Cut(ref kept, TonemapParts.Aberration, !(screen.ChromaticAberration > 0f));
        ShaderParts.Cut(ref kept, TonemapParts.SpeedBlur, !(screen.SpeedBlur > 0f));
        ShaderParts.Cut(ref kept, TonemapParts.Soften, !(screen.Blur > 0f));
        return kept;
    }

    /// <summary>The specialization constants for <paramref name="kept"/>: 1 for a part kept and 0 for one left out, by id.</summary>
    public static uint[] Constants(TonemapParts kept) => ShaderParts.Constants((uint)kept, Count);
}
