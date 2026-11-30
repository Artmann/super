using Super.Ui;

namespace Super;

/// <summary>The typefaces a game's interface uses besides the built-in one. Reached through the content's <c>Fonts</c>.</summary>
public sealed class ContentFonts
{
    private readonly IContentFiles _files;
    private readonly Dictionary<(string Path, string? Bold, int PixelSize), GameFont> _fonts = [];

    internal ContentFonts(IContentFiles files) => _files = files;

    /// <summary>
    /// Names a cooked font by the name of its file, such as <c>fonts/pirata-one.ttf</c>, with the
    /// file of its bold weight if it has one. Naming the same files again gives the same font. A
    /// name that isn't a cooked font stops here with a <see cref="ContentException"/>.
    /// </summary>
    public GameFont Font(string path, string? bold = null) => Get(path, bold, 0);

    /// <summary>Loads a font rasterized once at its native height and drawn at whole multiples of that height.</summary>
    public GameFont PixelFont(string path, int nativeSize, string? bold = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(nativeSize);
        return Get(path, bold, nativeSize);
    }

    private GameFont Get(string path, string? bold, int pixelSize)
    {
        var key = (path, bold, pixelSize);
        if (!_fonts.TryGetValue(key, out var font))
        {
            font = new GameFont(path, Read(path), bold, bold is null ? null : Read(bold)) { PixelSize = pixelSize };
            _fonts.Add(key, font);
        }

        return font;
    }

    private StbTrueTypeSharp.StbTrueType.stbtt_fontinfo Read(string path)
    {
        ContentNames.Require(_files, path, ContentKind.Data);
        return GameFont.Read(path, CookedBytes.Read(_files, path, "font"));
    }
}
