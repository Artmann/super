using System.Numerics;
using System.Reflection;
using StbTrueTypeSharp;
using Rendition;

namespace Super.Ui;

/// <summary>
/// Measures and draws text, with the pictures of its characters kept in one image.
/// Everything here happens on the CPU, so text measures the same with no GPU.
/// </summary>
/// <param name="grew">See <see cref="UiGlyphSheet"/>.</param>
internal sealed class GlyphAtlas(Action<float>? grew = null)
{
    /// <summary>The image's width and height, which double when a character doesn't fit.</summary>
    public int Size => _sheet.Size;

    private readonly StbTrueType.stbtt_fontinfo _regular = LoadFont("Inter-Regular.ttf");
    private readonly StbTrueType.stbtt_fontinfo _bold = LoadFont("Inter-Bold.ttf");

    // Read the first time text asks for them, so a game that never uses them doesn't pay for them.
    private readonly Lazy<StbTrueType.stbtt_fontinfo> _medium = new(() => LoadFont("Inter-Medium.ttf"));
    private readonly Lazy<StbTrueType.stbtt_fontinfo> _semiBold = new(() => LoadFont("Inter-SemiBold.ttf"));
    private readonly Lazy<StbTrueType.stbtt_fontinfo> _italic = new(() => LoadFont("Inter-Italic.ttf"));
    private readonly Dictionary<(GameFont? Font, FontWeight Weight, bool Italic, int Size), UiFontFace> _faces = [];
    private readonly UiGlyphSheet _sheet = new(grew);
    private readonly UiLineBreaker _lines = new();

    /// <summary>Goes up whenever <see cref="Pixels"/> changes.</summary>
    public int Version => _sheet.Version;

    /// <summary>White everywhere, with the shapes of the characters in alpha.</summary>
    public byte[] Pixels => _sheet.Pixels;

    /// <summary>
    /// How many pixels an interface unit covers. Characters are drawn and measured at their
    /// size in pixels, so they stay sharp, and lengths go in and out in interface units.
    /// </summary>
    public float Scale { get; set; } = 1f;

    public UiSize Measure(string text, in TextLook style, float? maxWidth)
    {
        var (face, units) = FontLayout(style);
        _lines.Wrap(text, face, style, maxWidth * units);
        float width = 0f;
        foreach (var line in _lines.Lines)
        {
            width = Math.Max(width, line.Width);
        }

        return new UiSize(width / units, _lines.Lines.Length * face.LineHeight / units);
    }

    /// <summary>
    /// The text as it shows at this width: all of it, or, when a line limit cut it, the
    /// part that shows followed by an ellipsis.
    /// </summary>
    public string Shown(string text, in TextLook style, float width)
    {
        if (style.LineLimit is null)
        {
            return text;
        }

        var (face, units) = FontLayout(style);
        _lines.Wrap(text, face, style, width * units);
        var last = _lines.Lines[^1];
        return last.Cut ? string.Concat(text.AsSpan(0, last.End), UiLineBreaker.Ellipsis.ToString()) : text;
    }

    /// <summary>
    /// Draws the text wrapped in the frame, or only its first <paramref name="shown"/> characters, laid out where the
    /// whole text puts them, so typed-out text doesn't jump a word to the next line as it grows.
    /// </summary>
    public void Draw(UiDrawList list, string text, in TextLook style, UiRect frame, int shown = int.MaxValue)
    {
        // Worked out in pixels, so characters land on whole pixels, then handed back in interface units.
        var (face, units) = FontLayout(style);
        bool pixel = style.Font is { PixelSize: > 0 };
        var paint = (style.Color, Kind: pixel ? OverlayKind.PixelGlyph : OverlayKind.Box);
        _lines.Wrap(text, face, style, frame.Width * units);
        float baseline = MathF.Round(frame.Y * units) + face.Ascent;
        float fraction = (float)style.Alignment / 2f;
        foreach (var line in _lines.Lines)
        {
            float room = Math.Max(frame.Width * units - line.Width, 0f);
            float pen = MathF.Round(frame.X * units + room * fraction);
            char previous = '\0';
            for (int i = line.Start; i < Math.Min(line.End, shown); i++)
            {
                char character = text[i];
                var glyph = face.Glyph(character);
                float advance = face.Advance(style, previous, character);
                float cell = style.MonospacedDigits && char.IsAsciiDigit(character) ? (advance - glyph.Advance) / 2f : face.Kerning(previous, character);
                AddGlyph(list, glyph, new Vector2(MathF.Round(pen + cell), baseline), units, paint);
                pen += advance;
                previous = character;
            }

            if (line.Cut)
            {
                AddGlyph(list, face.Glyph(UiLineBreaker.Ellipsis), new Vector2(MathF.Round(pen), baseline), units, paint);
            }

            baseline += face.LineHeight;
        }
    }

    /// <summary>Draws a character with its pen at x on the baseline, both in pixels.</summary>
    private void AddGlyph(UiDrawList list, UiGlyph glyph, Vector2 pen, float units, (Color Color, OverlayKind Kind) paint)
    {
        if (glyph.Width > 0)
        {
            var frame = new UiRect((pen.X + glyph.OffsetX) / units, (pen.Y + glyph.OffsetY) / units, glyph.Width / units, glyph.Height / units);
            var uvMin = new Vector2(glyph.SheetX, glyph.SheetY) / Size;
            var uvMax = new Vector2(glyph.SheetX + glyph.Width, glyph.SheetY + glyph.Height) / Size;
            list.Add(frame, new OverlayQuad { Kind = paint.Kind, UvMin = uvMin, UvMax = uvMax, Color = list.Nesting.Fade(paint.Color) });
        }
    }

    private static StbTrueType.stbtt_fontinfo LoadFont(string name)
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"{name} isn't built into Super.");
        byte[] data = new byte[stream.Length];
        stream.ReadExactly(data);
        return StbTrueType.CreateFont(data, 0) ?? throw new InvalidOperationException($"{name} could not be read.");
    }

    internal (UiFontFace Face, float Units) FontLayout(in TextLook style)
    {
        int nativeSize = style.Font?.PixelSize ?? 0;
        float requested = style.Size * Scale;
        int size = nativeSize > 0 ? nativeSize : Math.Max((int)MathF.Round(requested), 1);
        float multiple = nativeSize > 0 ? MathF.Max(MathF.Round(requested / nativeSize, MidpointRounding.AwayFromZero), 1f) : 1f;
        var key = KeyFor(style, size);
        if (!_faces.TryGetValue(key, out var face))
        {
            face = new UiFontFace(FontFor(key), size, _sheet, pixel: nativeSize > 0);
            _faces.Add(key, face);
        }

        return (face, Scale / multiple);
    }

    /// <summary>
    /// The face that draws this style. A font of your own has only regular and bold, and the built-in
    /// italic only a regular weight, so styles that would look the same share a face.
    /// </summary>
    private static (GameFont? Font, FontWeight Weight, bool Italic, int Size) KeyFor(in TextLook style, int size)
    {
        if (style.Font is { } chosen)
        {
            return (chosen, style.Bold ? FontWeight.Bold : FontWeight.Regular, false, size);
        }

        return style.Italic ? (null, FontWeight.Regular, true, size) : (null, style.Weight, false, size);
    }

    private StbTrueType.stbtt_fontinfo FontFor((GameFont? Font, FontWeight Weight, bool Italic, int Size) key)
    {
        if (key.Font is { } chosen)
        {
            return key.Weight == FontWeight.Bold ? chosen.Bold : chosen.Regular;
        }

        if (key.Italic)
        {
            return _italic.Value;
        }

        return key.Weight switch
        {
            FontWeight.Medium => _medium.Value,
            FontWeight.SemiBold => _semiBold.Value,
            FontWeight.Bold => _bold,
            _ => _regular,
        };
    }
}
