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
    public void Add(string problem) => Report(string.Empty, problem, fix: null);

    /// <summary>
    /// Adds a problem with one field, worded to follow the field's name, such as <c>must be more than 0</c>. The field
    /// is named as in the code or as in the file, and one inside another by its path: <c>Cost[1].Count</c>, or
    /// <c>Prices[axe]</c> for what a dictionary holds under a key. A field the record doesn't have is a mistake in the rule, so it throws.
    /// </summary>
    /// <param name="fix">
    /// How to put it right, such as a command of the game's own tool: one line of plain text, printed under the problem.
    /// </param>
    public void Add(string field, string problem, string? fix = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(field);
        Report(field, problem, fix);
    }

    private void Report(string field, string problem, string? fix)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(problem);
        if (fix is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(fix);
        }

        var log = new JsonProblemLog(_file.Path, _file.Json, _problems);
        var (name, offset) = RecordFields.Find(_file.Json, _type, field, _options);
        string text = OneLine(problem);
        // In one string with its problem, a fix can't be taken for a problem of its own or be parted from it.
        string below = fix is null ? string.Empty : $"{Environment.NewLine}    fix: {OneLine(fix)}";
        log.Report(log.LineOf(offset), (name.Length > 0 ? $"{name} {text}" : text) + below);
    }

    private static string OneLine(string text) => text.ReplaceLineEndings(" ");
}
