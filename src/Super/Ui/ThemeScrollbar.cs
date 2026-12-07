namespace Super.Ui;

/// <summary>
/// How a <see cref="Theme"/> draws a <see cref="ScrollView"/>'s bar: how thick it is, how short its thumb may get,
/// and its colours. The bar is drawn as rounded boxes in those colours, or from <see cref="TrackArt"/> and
/// <see cref="ThumbArt"/> where the theme has pictures for them.
/// </summary>
public sealed record ThemeScrollbar
{
    /// <summary>A thin, pale bar that suits dark and light themes.</summary>
    public static ThemeScrollbar Default { get; } = new();

    /// <summary>How wide a vertical bar is, and how tall a horizontal one. The content gives up this much room for it.</summary>
    public float Thickness { get; init; } = 10f;

    /// <summary>The shortest the thumb gets, so it stays easy to grab in long content.</summary>
    public float MinThumb { get; init; } = 28f;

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

    /// <summary>Draws one part of the bar: on its picture when it has one, and as a rounded box when it doesn't.</summary>
    internal void DrawPart(UiDrawList draw, UiRect area, PanelArt? art, Color fill)
    {
        if (art is { } picture)
        {
            picture.Draw(draw, area, fill);
        }
        else
        {
            draw.AddBox(area, fill, Thickness / 2f);
        }
    }
}
