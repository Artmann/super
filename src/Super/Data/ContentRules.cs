namespace Super;

/// <summary>
/// The game's own rules about its records, see <see cref="IContentRule{T}"/>. They're kept only while the content is
/// being checked, and run once the game has loaded, so a rule can look at every catalog.
/// </summary>
internal sealed class ContentRules
{
    private readonly List<Func<TextWriter, bool>> _rules = [];

    /// <summary>Whether the game gave any rules.</summary>
    public bool Any => _rules.Count > 0;

    /// <summary>Keeps a rule for the records its catalog has by the time the rules run.</summary>
    public void Add<T>(IContentRule<T> rule, Func<IReadOnlyList<(T Record, RecordProblems Problems)>> records)
        where T : notnull => _rules.Add(errors => Run(rule, records(), errors));

    /// <summary>
    /// Runs every rule. A rule that throws is named on <paramref name="errors"/>, and gives false, as then not
    /// everything was checked.
    /// </summary>
    public bool Run(TextWriter errors)
    {
        bool passed = true;
        foreach (var rule in _rules)
        {
            passed &= rule(errors);
        }

        return passed;
    }

    private static bool Run<T>(IContentRule<T> rule, IReadOnlyList<(T Record, RecordProblems Problems)> records, TextWriter errors)
        where T : notnull
    {
        string? first = null;
        int failed = 0;
        foreach (var (record, problems) in records)
        {
            try
            {
                rule.Check(record, problems);
            }
            catch (Exception error)
            {
                // Either a mistake in the rule, or a record it looks up was left out for a mistake of its own.
                first ??= $"{problems.File}: {error.GetType().Name}: {error.Message}";
                failed++;
            }
        }

        if (first is not null)
        {
            string more = failed > 1 ? $" It failed on {failed - 1} more." : string.Empty;
            errors.WriteLine($"The rule {rule.GetType().Name} failed on {first}{more}");
        }

        return first is null;
    }
}
