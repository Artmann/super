using System.Text.RegularExpressions;

namespace Super.WebExamples;

/// <summary>An example game: its name, its project file and the README's line about it.</summary>
internal sealed record Example(string Name, string Project, string Description);

/// <summary>Finds the examples in the repository, in the order the README lists them.</summary>
internal static partial class ExampleList
{
    /// <summary>
    /// Every folder in <c>examples</c> with a project of its own name, such as <c>examples/Reef/Reef.csproj</c>, that
    /// imports <c>Super.targets</c>, which is what makes a page for the browser. One that doesn't, such as ComputeGrid,
    /// would build for the browser for a minute and make no page. They come in the README's order, which goes from the
    /// simplest up, and any the README doesn't list come last.
    /// </summary>
    public static IReadOnlyList<Example> Find(string root)
    {
        var readme = Path.Combine(root, "README.md");
        var described = File.Exists(readme) ? Descriptions(File.ReadAllText(readme)) : [];
        var order = described.Keys.ToList();
        return Directory.GetDirectories(Path.Combine(root, "examples"))
            .Select(folder => (Name: Path.GetFileName(folder), Project: Path.Combine(folder, Path.GetFileName(folder) + ".csproj")))
            .Where(example => File.Exists(example.Project) && File.ReadAllText(example.Project).Contains("Super.targets", StringComparison.OrdinalIgnoreCase))
            .Select(example => new Example(example.Name, example.Project, described.GetValueOrDefault(example.Name, "")))
            .OrderBy(example => order.IndexOf(example.Name) is var at and >= 0 ? at : int.MaxValue)
            .ThenBy(example => example.Name, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// The README's examples table, as each example's name and its description, in the table's order. A row looks
    /// like <c>| [Reef](examples/Reef) | 6,240 schooling fish |</c>.
    /// </summary>
    public static Dictionary<string, string> Descriptions(string readme)
    {
        var descriptions = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match row in TableRow().Matches(readme))
        {
            descriptions.TryAdd(row.Groups["name"].Value, row.Groups["description"].Value.Trim());
        }

        return descriptions;
    }

    [GeneratedRegex(@"^\|\s*\[(?<name>\w+)\]\(examples/\k<name>/?\)\s*\|(?<description>.*)\|\s*$", RegexOptions.Multiline)]
    private static partial Regex TableRow();
}
