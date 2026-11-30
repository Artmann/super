using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Super.WebExamples;

/// <summary>Writes the gallery's page, <c>index.html</c>, listing the examples that have been published.</summary>
internal static partial class Gallery
{
    /// <summary>Where the examples' data goes in the page's template.</summary>
    private const string Placeholder = "/*EXAMPLES*/[]";

    /// <summary>
    /// Writes <c>index.html</c> into the gallery's folder, with a card for every example published there, that is,
    /// with an <c>index.html</c> in a folder of its name. Returns the names it lists.
    /// </summary>
    public static IReadOnlyList<string> Write(string gallery, IReadOnlyList<Example> examples)
    {
        var published = examples.Where(example => File.Exists(Path.Combine(gallery, example.Name, "index.html"))).ToList();
        var cards = published.Select(example => new
        {
            name = example.Name,
            description = DescriptionHtml(example.Description),
            picture = File.Exists(Path.Combine(gallery, "pictures", example.Name + ".png")) ? $"pictures/{example.Name}.png" : null,
        });

        // The default encoder escapes <, > and &, so nothing in the data can close the script it sits in.
        var page = Template().Replace(Placeholder, JsonSerializer.Serialize(cards));
        Directory.CreateDirectory(gallery);
        File.WriteAllText(Path.Combine(gallery, "index.html"), page);
        return published.Select(example => example.Name).ToList();
    }

    /// <summary>
    /// The README's Markdown description as HTML: escaped, with links kept as their text and code spans as
    /// <c>code</c>, since a link to the repository goes nowhere from the gallery.
    /// </summary>
    public static string DescriptionHtml(string markdown)
    {
        var html = WebUtility.HtmlEncode(markdown);
        html = Link().Replace(html, "${text}");
        return CodeSpan().Replace(html, "<code>${code}</code>");
    }

    private static string Template()
    {
        using var stream = typeof(Gallery).Assembly.GetManifestResourceStream("gallery.html")
            ?? throw new InvalidOperationException("The gallery's template isn't in the tool.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    [GeneratedRegex(@"\[(?<text>[^\]]+)\]\([^)]*\)")]
    private static partial Regex Link();

    [GeneratedRegex("`(?<code>[^`]+)`")]
    private static partial Regex CodeSpan();
}
