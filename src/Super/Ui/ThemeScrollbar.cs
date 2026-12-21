namespace Super.Ui;

/// <summary>
/// How a <see cref="Theme"/> draws a <see cref="ScrollView"/>'s bar: how thick it is, how short its thumb may get,
/// and its colours. The bar is drawn as rounded boxes in those colours, or from <see cref="TrackArt"/> and
/// <see cref="ThumbArt"/> where the theme has pictures for them.
/// </summary>
public sealed record ThemeScrollbar
{
    /// <summary>
    /// A slim, see-through pale thumb with no track, like the bars on a Mac, for dark themes. It widens and brightens while
    /// the pointer is over the bar.
    /// </summary>
    public static ThemeScrollbar Default { get; } = new();

    /// <summary>The same slim bar in a see-through dark grey, for light themes. <see cref="Theme.Light"/> uses it.</summary>
    public static ThemeScrollbar Light { get; } = new()
    {
        Thumb = new Color(0f, 0f, 0f, 0.45f),
        ThumbHover = new Color(0f, 0f, 0f, 0.65f),
    };

    /// <summary>
    /// How wide a vertical bar is, and how tall a horizontal one. The content gives up this much room for it, and the bar
    /// takes presses across all of it. The bar takes at most half the view's width (or height), so the content can still
    /// be reached; less than 0 is 0.
    /// </summary>
    public float Thickness { get; init; } = 10f;

    /// <summary>The shortest the thumb gets, so it stays easy to grab in long content. Less than 0 is 0.</summary>
    public float MinThumb { get; init; } = 28f;

    /// <summary>
    /// How far a thumb drawn as a box keeps in from each side of the bar, so it's thinner than the room the bar takes.
    /// A thumb drawn from <see cref="ThumbArt"/> fills the bar. Less than 0 is 0.
    /// </summary>
    public float ThumbInset { get; init; } = 3f;

    /// <summary><see cref="ThumbInset"/> while the pointer is over the bar. Smaller than it, the thumb widens to be grabbed.</summary>
    public float ThumbHoverInset { get; init; } = 1.5f;

    /// <summary>The track the thumb runs along. Clear by default, so the bar sits in the panel it's part of.</summary>
    public Color Track { get; init; } = new(1f, 1f, 1f, 0f);

    /// <summary>The thumb.</summary>
    public Color Thumb { get; init; } = new(1f, 1f, 1f, 0.1f);

    /// <summary>The thumb while the pointer is over the bar.</summary>
    public Color ThumbHover { get; init; } = new(1f, 1f, 1f, 0.2f);

    /// <summary>The picture the track is drawn from instead of its box. A <see cref="PanelArt.Tinted"/> one takes <see cref="Track"/>.</summary>
    public PanelArt? TrackArt { get; init; }

    /// <summary>The picture the thumb is drawn from instead of its box. A <see cref="PanelArt.Tinted"/> one takes <see cref="Thumb"/>, or <see cref="ThumbHover"/> under the pointer.</summary>
    public PanelArt? ThumbArt { get; init; }

    /// <summary>The picture the thumb is drawn from while the pointer is over the bar, in place of <see cref="ThumbArt"/>. Without one, <see cref="ThumbArt"/> stays, and shows the hover only when it's tinted.</summary>
    public PanelArt? ThumbHoverArt { get; init; }

    /// <summary>How thick the bar is in a view this wide across it (or tall, for a horizontal bar): <see cref="Thickness"/>, held to half of it.</summary>
    internal float LaneIn(float across) => Thickness >= 0f ? Math.Min(Thickness, Math.Max(across, 0f) / 2f) : 0f;

    /// <summary><see cref="MinThumb"/>, never less than 0.</summary>
    internal float ShortestThumb => MinThumb >= 0f ? MinThumb : 0f;

    /// <summary>Draws the track, then the thumb, lit when the pointer is over the bar.</summary>
    internal void Draw(UiDrawList draw, UiScrollBar bar, bool lit)
    {
        DrawPart(draw, bar.Track, TrackArt, Track, bar.Track);
        var thumbBox = Inside(bar.Thumb, lit ? ThumbHoverInset : ThumbInset, bar.Vertical);
        DrawPart(draw, bar.Thumb, lit ? ThumbHoverArt ?? ThumbArt : ThumbArt, lit ? ThumbHover : Thumb, thumbBox);
    }

    /// <summary>
    /// Draws one part of the bar: on its picture across <paramref name="area"/> when it has one, and otherwise as
    /// <paramref name="box"/> with round ends. A clear box isn't drawn.
    /// </summary>
    private static void DrawPart(UiDrawList draw, UiRect area, PanelArt? art, Color fill, UiRect box)
    {
        if (art is { } picture)
        {
            picture.Draw(draw, area, fill);
            return;
        }

        if (fill.A <= 0f)
        {
            return;
        }

        draw.AddBox(box, fill, Math.Min(box.Width, box.Height) / 2f);
    }

    /// <summary><paramref name="area"/> kept <paramref name="inset"/> in from the bar's sides, and never thinner than 1.</summary>
    private static UiRect Inside(UiRect area, float inset, bool vertical)
    {
        float across = vertical ? area.Width : area.Height;
        float keep = Math.Clamp(inset, 0f, Math.Max(across - 1f, 0f) / 2f);
        return vertical
            ? new UiRect(area.X + keep, area.Y, area.Width - 2f * keep, area.Height)
            : new UiRect(area.X, area.Y + keep, area.Width, area.Height - 2f * keep);
    }
}
