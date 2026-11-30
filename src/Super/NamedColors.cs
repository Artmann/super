using System.Numerics;
using System.Text.Json;

namespace Super;

/// <summary>
/// A game's named colours, read from <c>palette.json</c> at the root of its content: an object of names and sRGB hex
/// values, such as <c>{ "grass": "#9DBF4E", "haze": "#B8C4E0" }</c>. Model sidecars and material graphs name the same
/// colours while they cook, and the game reads them through <see cref="Content.Palette"/>, so one file sets the look.
/// </summary>
public sealed class NamedColors
{
    /// <summary>The file's name at the root of the content.</summary>
    public const string FileName = "palette.json";

    private static readonly JsonDocumentOptions Lenient = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly Dictionary<string, Color> _colors;
    private readonly string _file;

    private NamedColors(Dictionary<string, Color> colors, string file)
    {
        _colors = colors;
        _file = file;
    }

    /// <summary>Every name, in the file's order.</summary>
    public IReadOnlyCollection<string> Names => _colors.Keys;

    /// <summary>
    /// Reads a palette. <paramref name="file"/> names it in the message of the <see cref="FormatException"/> thrown when
    /// it isn't an object of hex colours.
    /// </summary>
    public static NamedColors Parse(ReadOnlySpan<byte> json, string file = FileName)
    {
        if (json.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            json = json[3..];
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json.ToArray(), Lenient);
        }
        catch (JsonException exception)
        {
            throw new FormatException($"{file} isn't JSON: {exception.Message}", exception);
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new FormatException($"{file} must be an object of names and hex colours, such as {{ \"grass\": \"#9DBF4E\" }}.");
            }

            var colors = new Dictionary<string, Color>(StringComparer.Ordinal);
            foreach (var property in document.RootElement.EnumerateObject())
            {
                colors[property.Name] = Read(property, file);
            }

            return new NamedColors(colors, file);
        }
    }

    /// <summary>The palette of cooked content, or a <see cref="ContentException"/> naming the file.</summary>
    internal static NamedColors Read(IContentFiles files)
    {
        ContentNames.Require(files, FileName, ContentKind.Data);
        try
        {
            return Parse(files.Read(FileName));
        }
        catch (Exception problem) when (problem is FormatException or IOException or UnauthorizedAccessException)
        {
            throw new ContentException([problem.Message]);
        }
    }

    private static Color Read(JsonProperty property, string file)
    {
        if (property.Value.ValueKind == JsonValueKind.String)
        {
            try
            {
                return Color.Hex(property.Value.GetString()!);
            }
            catch (FormatException)
            {
                // Reported below, naming the file and the colour.
            }
        }

        throw new FormatException($"{file}: \"{property.Name}\" must be a hex colour such as \"#9DBF4E\", not {property.Value.GetRawText()}.");
    }

    /// <summary>Whether the palette has a colour called <paramref name="name"/>, and the colour in sRGB if so.</summary>
    public bool TryGet(string name, out Color srgb) => _colors.TryGetValue(name, out srgb);

    /// <summary>A colour as written, in sRGB from 0 to 1. A name the palette lacks throws, naming the file and the names it has.</summary>
    public Color Srgb(string name) => _colors.TryGetValue(name, out var color) ? color : throw new KeyNotFoundException(Missing(name));

    /// <summary>A colour as light, for a light, a tint or the haze: see <see cref="Color.Linear"/>.</summary>
    public Vector3 Linear(string name) => Srgb(name).Linear;

    /// <summary>The message for a name the palette lacks.</summary>
    public string Missing(string name) =>
        _colors.Count == 0
            ? $"{_file} has no colour called \"{name}\"; it has no colours at all."
            : $"{_file} has no colour called \"{name}\". It has: {string.Join(", ", _colors.Keys)}.";
}
