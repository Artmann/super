using System.Text.Json;

namespace Super;

/// <summary>
/// Where an <see cref="IContentRule{T}"/> puts what's wrong with a record. Each problem is printed with the record's
/// file and the line of the field, like the mistakes Super finds itself.
/// </summary>
public sealed class RecordProblems
{
    private readonly CheckedFile _file;
    private readonly Type _type;
    private readonly JsonSerializerOptions _options;
    private readonly List<string> _problems;

    internal RecordProblems(CheckedFile file, Type type, JsonSerializerOptions options, List<string> problems)
    {
        _file = file;
        _type = type;
        _options = options;
        _problems = problems;
    }

    /// <summary>The file the record was read from.</summary>
    internal string File => _file.Path;

    /// <summary>Adds a problem with the record as a whole, as a sentence such as <c>nothing makes this item</c>.</summary>
    public void Add(string problem) => Report(string.Empty, problem);

    /// <summary>
    /// Adds a problem with one field, worded to follow the field's name, such as <c>must be more than 0</c>. The field
    /// is named as in the code or as in the file, and one inside another by its path: <c>Cost[1].Count</c>, or
    /// <c>Prices[axe]</c> for what a dictionary holds under a key. A field the record doesn't have is a mistake in the rule, so it throws.
    /// </summary>
    public void Add(string field, string problem)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(field);
        Report(field, problem);
    }

    private void Report(string field, string problem)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(problem);
        var log = new JsonProblemLog(_file.Path, _file.Json, _problems);
        var (name, offset) = RecordFields.Find(_file.Json, _type, field, _options);
        string text = problem.ReplaceLineEndings(" "); // A problem is always one line.
        log.Report(log.LineOf(offset), name.Length > 0 ? $"{name} {text}" : text);
    }
}
