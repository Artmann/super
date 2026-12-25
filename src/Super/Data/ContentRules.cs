namespace Super;

/// <summary>
/// The game's own rules about its records, see <see cref="IContentRule{T}"/>. They're kept only while the content is
/// being checked, and run once the game has loaded, so a rule can look at every catalog.
/// </summary>
internal sealed class ContentRules
{
    private readonly List<Func<TextWriter, bool, bool>> _rules = [];

    /// <summary>Whether the game gave any rules.</summary>
    public bool Any => _rules.Count > 0;

    /// <summary>Keeps a rule for the records its catalog has by the time the rules run.</summary>
    public void Add<T>(IContentRule<T> rule, Func<IReadOnlyList<(T Record, RecordProblems Problems)>> records)
        where T : notnull => _rules.Add((errors, mistakes) => Run(rule, records(), errors, mistakes));

    /// <summary>
    /// Runs every rule. A rule that throws is named on <paramref name="errors"/>, and gives false, as then not
    /// everything was checked.
    /// </summary>
    /// <param name="mistakes">Whether loading found mistakes, which can make a rule miss a record it looks up.</param>
    public bool Run(TextWriter errors, bool mistakes)
    {
        bool passed = true;
        // A copy, as a rule may add another. That one comes too late to run.
        foreach (var rule in _rules.ToArray())
        {
            passed &= rule(errors, mistakes);
        }

        return passed;
    }

    private static bool Run<T>(IContentRule<T> rule, IReadOnlyList<(T Record, RecordProblems Problems)> records, TextWriter errors, bool mistakes)
        where T : notnull
    {
        (string File, Exception Error)? first = null;
        int failed = 0;
        foreach (var (record, problems) in records)
        {
            try
            {
                rule.Check(record, problems);
            }
            catch (Exception error)
            {
                first ??= (problems.File, error);
                failed++;
            }
        }

        if (first is var (file, thrown))
        {
            string where = failed > 1 ? $"{file} and {failed - 1} more" : file;
            // A lookup that finds nothing, beside other mistakes, is most likely a broken reference or a record left out.
            string what = mistakes && thrown is KeyNotFoundException
                ? $"couldn't check {where}, probably because of another mistake in the content"
                : $"failed on {where}";
            errors.WriteLine($"The rule {NameOf(rule.GetType())} {what}: {thrown.GetType().Name}: {thrown.Message}");
        }

        return first is null;
    }

    /// <summary>The type's name as code writes it, such as <c>AtLeast&lt;Item&gt;</c>.</summary>
    private static string NameOf(Type type) => type.IsGenericType
        ? $"{type.Name.Split('`')[0]}<{string.Join(", ", type.GetGenericArguments().Select(NameOf))}>"
        : type.Name;
}
