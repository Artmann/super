namespace Super.Ui;

/// <summary>
/// How a <see cref="Theme"/> draws a <see cref="ScrollView"/>'s bar: how thick it is, how short its thumb may get,
/// and its colours, and how far the wheel moves the view. The bar is drawn as rounded boxes in those colours, or from <see cref="TrackArt"/> and
/// <see cref="ThumbArt"/> where the theme has pictures for them.
/// </summary>
public sealed record ThemeScrollbar
{
    /// <summary>A thin, pale bar that suits dark and light themes.</summary>
    public static ThemeScrollbar Default { get; } = new();

    /// <summary>
    /// How wide a vertical bar is, and how tall a horizontal one. The content gives up this much room for it. The bar
    /// takes at most half the view's width (or height), so the content can still be reached; less than 0 is 0.
    /// </summary>
    public float Thickness { get; init; } = 10f;

    /// <summary>The shortest the thumb gets, so it stays easy to grab in long content. Less than 0 is 0.</summary>
    public float MinThumb { get; init; } = 28f;

    /// <summary>How far one notch of the wheel moves the content. Less than 0 is 0, and the wheel then moves nothing.</summary>
    public float WheelStep { get; init; } = 48f;

    /// <summary>The track the thumb runs along.</summary>
    public Color Track { get; init; } = new(1f, 1f, 1f, 0.05f);

    /// <summary>The thumb.</summary>
    public Color Thumb { get; init; } = new(1f, 1f, 1f, 0.3f);

    /// <summary>The thumb while the pointer is over the bar.</summary>
    public Color ThumbHover { get; init; } = new(1f, 1f, 1f, 0.5f);

    /// <summary>The picture the track is drawn from instead of its box. A <see cref="PanelArt.Tinted"/> one takes <see cref="Track"/>.</summary>
    public PanelArt? TrackArt { get; init; }

    /// <summary>The picture the thumb is drawn from instead of its box. A <see cref="PanelArt.Tinted"/> one takes <see cref="Thumb"/>, or <see cref="ThumbHover"/> under the pointer.</summary>
    public PanelArt? ThumbArt { get; init; }

    /// <summary>The picture the thumb is drawn from while the pointer is over the bar, in place of <see cref="ThumbArt"/>. Without one, <see cref="ThumbArt"/> stays, and shows the hover only when it's tinted.</summary>
    public PanelArt? ThumbHoverArt { get; init; }

    /// <summary>How thick the bar is in a view this wide across it (or tall, for a horizontal bar): <see cref="Thickness"/>, held to half of it.</summary>
    internal float LaneIn(float across) => Thickness >= 0f ? Math.Min(Thickness, Math.Max(across, 0f) / 2f) : 0f;

    /// <summary><see cref="WheelStep"/>, never less than 0.</summary>
    internal float WheelDistance => WheelStep >= 0f ? WheelStep : 0f;

    /// <summary><see cref="MinThumb"/>, never less than 0.</summary>
    internal float ShortestThumb => MinThumb >= 0f ? MinThumb : 0f;

    /// <summary>Draws the track, then the thumb, lit when the pointer is over the bar.</summary>
    internal void Draw(UiDrawList draw, UiScrollBar bar, bool lit)
    {
        DrawPart(draw, bar.Track, TrackArt, Track);
        DrawPart(draw, bar.Thumb, lit ? ThumbHoverArt ?? ThumbArt : ThumbArt, lit ? ThumbHover : Thumb);
    }

    /// <summary>Draws one part of the bar: on its picture when it has one, and as a box with round ends when it doesn't.</summary>
    private static void DrawPart(UiDrawList draw, UiRect area, PanelArt? art, Color fill)
    {
        if (art is { } picture)
        {
            picture.Draw(draw, area, fill);
        }
        else
        {
            draw.AddBox(area, fill, Math.Min(area.Width, area.Height) / 2f);
        }
    }
}
