namespace Rendition;

/// <summary>How a draw is kept or left out beyond what each view can see. See <see cref="DrawItem.Marks"/>.</summary>
[Flags]
public enum DrawMarks : byte
{
    /// <summary>Drawn wherever it's seen, as usual.</summary>
    None = 0,

    /// <summary>
    /// Never culled: drawn by every view whose layers it shares, wherever it is and however small, for something
    /// that must never pop, such as a held weapon or a skybox prop placed far away.
    /// </summary>
    AlwaysDrawn = 1,

    /// <summary>
    /// Drawn only by picture cameras, and left out of the window, every shadow, the probes, reflections and bakes, so a
    /// character posed for a portrait never shows in the level. See <see cref="PictureCamera"/>.
    /// </summary>
    PicturesOnly = 2,
}
