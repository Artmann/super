namespace Super.Ui;

/// <summary>
/// How a <see cref="Theme"/> draws the caret in a <see cref="TextField"/>: how wide it is, its colour, and whether it
/// keeps to whole pixels. It's as tall as a line of the field's text.
/// </summary>
public sealed record ThemeCaret
{
    /// <summary>A thin line in the text's colour.</summary>
    public static ThemeCaret Default { get; } = new();

    /// <summary>How wide the caret is. Less than 0 is 0.</summary>
    public float Width { get; init; } = 1.5f;

    /// <summary>The caret's colour. Without one it takes the text's.</summary>
    public Color? Color { get; init; }

    /// <summary>
    /// Whether the caret's edges are moved to whole pixels, so it's drawn hard-edged beside pixel art. Its width is
    /// then a whole number of pixels too, and at least one.
    /// </summary>
    public bool Snapped { get; init; }

    /// <summary>The room a field leaves for the caret after its text: <see cref="Width"/>, never less than 0.</summary>
    internal float Room => Width >= 0f ? Width : 0f;

    /// <summary>How far in a field's prompt starts: past the caret, with a gap of half its width so they don't touch.</summary>
    internal float PromptInset => Room * 1.5f;

    /// <summary>Draws the caret with its leading edge at <paramref name="x"/>, down a line that starts at <paramref name="y"/>, in a field whose text is <paramref name="text"/>.</summary>
    internal void Draw(UiDrawList draw, float x, float y, float height, Color text)
    {
        var area = new UiRect(x, y, Room, height);
        draw.AddBox(Snapped ? OnPixels(area, draw.Scale) : area, Color ?? text, 0f);
    }

    /// <summary>The area with its edges on the nearest whole pixels, at least a pixel wide, where a unit is <paramref name="scale"/> pixels.</summary>
    private static UiRect OnPixels(UiRect area, float scale)
    {
        float left = MathF.Round(area.X * scale);
        float top = MathF.Round(area.Y * scale);
        float width = Math.Max(MathF.Round(area.Width * scale), 1f);
        float height = MathF.Round(area.Bottom * scale) - top;
        return new UiRect(left / scale, top / scale, width / scale, height / scale);
    }
}
