using System.Text.Json;

namespace Super;

/// <summary>
/// Writes down what's wrong with one JSON file, each problem with the file's path and the line it's on.
/// Problems go into a list shared by every file of a read, so it says whether this file added any.
/// </summary>
internal sealed class JsonProblemLog
{
    private readonly string _path;
    private readonly List<string> _problems;
    private readonly List<int> _lineStarts;
    private readonly int _problemsBefore;

    // Where in the file the JSON being checked starts, when it's a part of it, and how much before that isn't in the file.
    private readonly int _start;
    private readonly int _lead;

    // The one line every problem goes on, or null for the line each is on.
    private readonly int? _line;

    public JsonProblemLog(string path, ReadOnlySpan<byte> json, List<string> problems)
    {
        _path = path;
        _problems = problems;
        _problemsBefore = problems.Count;
        _lineStarts = [0];
        for (int i = 0; i < json.Length; i++)
        {
            if (json[i] == (byte)'\n')
            {
                _lineStarts.Add(i + 1);
            }
        }
    }

    private JsonProblemLog(JsonProblemLog file, int start, int lead, int? line)
    {
        _path = file._path;
        _problems = file._problems;
        _problemsBefore = file._problems.Count;
        _lineStarts = file._lineStarts;
        _start = start;
        _lead = lead;
        _line = line;
    }

    /// <summary>Whether this file has added no problems.</summary>
    public bool Passed => _problems.Count == _problemsBefore;

    /// <summary>Strips the serializer's position off its message, since the place is already named.</summary>
    public static string Plain(string message)
    {
        int position = message.IndexOf(" LineNumber:", StringComparison.Ordinal);
        int path = message.IndexOf(" Path:", StringComparison.Ordinal);
        int end = path >= 0 ? path : position;
        return end >= 0 ? message[..end].TrimEnd(' ', '.', '|') : message;
    }

    /// <summary>A field's name inside another: <c>a.b</c>, or just the name at the top of the file.</summary>
    public static string FieldPath(string field, string name) => field.Length > 0 ? $"{field}.{name}" : name;

    /// <summary>
    /// The log for a part of the file checked on its own, from the byte <paramref name="start"/> on.
    /// <paramref name="lead"/> is how many bytes were put before it that the file doesn't have.
    /// </summary>
    public JsonProblemLog Part(int start, int lead) => new(this, start, lead, null);

    /// <summary>The log for JSON that isn't in the file as it is, but comes from this line of it.</summary>
    public JsonProblemLog AllOn(int line) => new(this, 0, 0, line);

    public void Report(int line, string problem) => _problems.Add($"{_path}:{line}: {problem}");

    /// <summary>Reports a problem at a place that <see cref="PlaceOf"/> gave.</summary>
    public void Report(string place, string problem) => _problems.Add($"{place}: {problem}");

    /// <summary>The line, from 1, that a byte of the file is on.</summary>
    public int LineOf(long offset)
    {
        if (_line is { } line)
        {
            return line;
        }

        int found = _lineStarts.BinarySearch(_start + Math.Max((int)offset - _lead, 0));
        return found >= 0 ? found + 1 : ~found;
    }

    /// <summary>Where a byte of the file is, as the path and its line.</summary>
    public string PlaceOf(long offset) => $"{_path}:{LineOf(offset)}";

    /// <summary>Reports that the file isn't JSON at all, where the reader stopped.</summary>
    public void NotJson(JsonException error) =>
        Report((int)(error.LineNumber ?? 0) + 1, $"this is not valid JSON: {Plain(error.Message)}");

    /// <summary>Reports that the value the reader is on must be something else, and skips past it.</summary>
    public void Wrong(ref Utf8JsonReader reader, string field, string word)
    {
        string what = field.Length > 0 ? field : "this file";
        Report(LineOf(reader.TokenStartIndex), $"{what} must be {word}");
        reader.Skip();
    }
}
