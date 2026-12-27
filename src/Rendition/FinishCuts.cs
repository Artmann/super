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

    /// <summary>
    /// Whether the finish pass would only copy the tonemapped picture: no transition, split or resize, and every last
    /// touch of <paramref name="picture"/> at none or left out by <paramref name="off"/>, each read as finish.frag reads it.
    /// </summary>
    public static bool OnlyCopies(in PictureSettings picture, RenderEffects off, in TransitionConstants transition)
    {
        if (!off.HasFlag(RenderEffects.Dither) || transition.Style.X > 0.5f || Kept(transition) != FinishParts.None)
        {
            return false;
        }

        var post = PostGrade.Without(picture.Post, off);
        var retro = picture.Retro.Pack(off);
        return post is { Sharpen: <= 0f, Vignette: 0f, Grain: 0f } && !(retro.X > 0f || retro.Y > 0f) && !ShowsOver(post.Screen);
    }

    // Whether any of the screen effects the finish pass draws shows. The rest are the tonemap's.
    private static bool ShowsOver(in ScreenEffects screen) =>
        screen.Flash > 0f || screen.Fade > 0f || screen.Desaturate > 0f || screen.EdgeTint.Strength > 0f || screen.SecondEdgeTint.Strength > 0f
        || (screen.Canvas is not null && screen.CanvasStrength > 0f);

    /// <summary>The specialization constants for <paramref name="kept"/>: 1 for a part kept and 0 for one left out, by id.</summary>
    public static uint[] Constants(FinishParts kept) => ShaderParts.Constants((uint)kept, Count);
}
