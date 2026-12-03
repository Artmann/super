namespace Super.WebExamples;

/// <summary>What a run over many examples said about one that didn't publish.</summary>
internal static class PublishFailures
{
    /// <summary>
    /// Writes the example's log from the run's <paramref name="output"/> and <paramref name="why"/> its page wasn't
    /// made, and says that it didn't publish with its first few errors.
    /// </summary>
    public static async Task Report(Example example, string log, IReadOnlyList<string> output, string why)
    {
        await File.WriteAllLinesAsync(log, [.. WhatWentWrong(output, example), why]);
        Console.WriteLine($"  {example.Name} didn't publish. What dotnet said is in {log}");
        foreach (var error in ItsErrors(output, example).Append(why).Where(error => error != "").Take(3))
        {
            Console.WriteLine($"    {error}");
        }
    }

    /// <summary>
    /// The lines of a run over many examples that bear on <paramref name="example"/>: those that name its project,
    /// and every error, since one in a project they share stops them all.
    /// </summary>
    internal static IEnumerable<string> WhatWentWrong(IEnumerable<string> output, Example example) =>
        output.Where(line => line.Contains(example.Project, StringComparison.OrdinalIgnoreCase) || line.Contains(": error ", StringComparison.Ordinal))
            .Distinct();

    /// <summary>
    /// The errors MSBuild gave <paramref name="example"/>'s own project, each once and without the project's path that
    /// ends the line, such as Super.targets saying Jolt isn't built for WebAssembly.
    /// </summary>
    internal static IEnumerable<string> ItsErrors(IEnumerable<string> output, Example example) =>
        output.Where(line => line.Contains(": error ", StringComparison.Ordinal) && line.TrimEnd().EndsWith($"[{example.Project}]", StringComparison.OrdinalIgnoreCase))
            .Select(line => line.Trim()[..^(example.Project.Length + 2)].TrimEnd())
            .Distinct();
}
