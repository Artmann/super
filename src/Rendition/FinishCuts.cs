using Rendition.Passes;

namespace Rendition;

/// <summary>
/// The parts of the finish pass, which a frame keeps or leaves out of the pipeline it finishes with. Each is a
/// specialization constant in Shaders/finish_cuts.glsl, whose ids follow the bits here.
/// </summary>
[Flags]
internal enum FinishParts : uint
{
    None = 0,
    Split = 1u << 0,
    HeldBlend = 1u << 1,
    Resize = 1u << 2,
    All = (1u << 3) - 1,
}

/// <summary>
/// Which parts of the finish pass a frame builds in. A part is left out only where the frame's transition already
/// leaves it nothing to do, so the pipeline without it finishes exactly as the one with it.
/// </summary>
internal static class FinishCuts
{
    /// <summary>How many parts there are, one specialization constant each.</summary>
    public const int Count = 3;

    /// <summary>
    /// The parts a frame drawn with <paramref name="transition"/> needs: the split goes when the picture isn't split,
    /// the held picture's blend when no dissolve, wipe or iris is under way, and the resize when the scene is the
    /// window's size, as it is under TAAU. Read as finish.frag reads them.
    /// </summary>
    public static FinishParts Kept(in TransitionConstants transition)
    {
        var kept = FinishParts.All;
        int kind = (int)(transition.Style.X + 0.5f);
        ShaderParts.Cut(ref kept, FinishParts.Split, !(transition.Split.Z > 0.5f));
        ShaderParts.Cut(ref kept, FinishParts.HeldBlend, kind < (int)TransitionStyle.Dissolve);
        ShaderParts.Cut(ref kept, FinishParts.Resize, !(transition.Style.Z > 0.5f));
        return kept;
    }

    /// <summary>The specialization constants for <paramref name="kept"/>: 1 for a part kept and 0 for one left out, by id.</summary>
    public static uint[] Constants(FinishParts kept) => ShaderParts.Constants((uint)kept, Count);
}
