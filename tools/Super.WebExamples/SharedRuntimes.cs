using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace Super.WebExamples;

/// <summary>
/// Which examples can share a runtime, as the build says while it runs. SharedTrim.targets gives each example a key
/// made from the assemblies it uses, and the build prints it; the build publishes the first example of each key in
/// full, and the others' pages are made from that one's.
/// </summary>
internal sealed partial class SharedRuntimes
{
    private readonly ConcurrentDictionary<string, string> keys = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Notes an example's key, when the line is one the build printed to say it.</summary>
    public void Note(string line)
    {
        var runtime = RuntimeLine().Match(line);
        if (runtime.Success)
        {
            keys[Path.GetFullPath(runtime.Groups["project"].Value.Trim())] = runtime.Groups["key"].Value;
        }
    }

    /// <summary>
    /// The first of <paramref name="candidates"/> that <paramref name="example"/> shares a runtime with, which may be
    /// itself, or null when there is none or the build never said the example's key, as when it didn't build.
    /// </summary>
    public Example? Lead(Example example, IEnumerable<Example> candidates)
    {
        if (!keys.TryGetValue(Path.GetFullPath(example.Project), out var key))
        {
            return null;
        }

        return candidates.FirstOrDefault(candidate =>
            keys.TryGetValue(Path.GetFullPath(candidate.Project), out var theirs) && theirs == key);
    }

    /// <summary>The line the traversal prints for each example, such as <c>Runtime 1234 C:\...\Reef.csproj</c>.</summary>
    [GeneratedRegex(@"^\s*Runtime (?<key>-?\w+) (?<project>.+)$")]
    private static partial Regex RuntimeLine();
}
