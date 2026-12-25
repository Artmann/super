using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Super;

/// <summary>
/// Walks one JSON file alongside the shape of its record, and writes down everything
/// wrong with it. The serializer can't do this: it stops at the first problem, and it
/// doesn't report the line an object started on.
/// </summary>
internal sealed class ContentValidator
{
    private const string SchemaField = "$schema";
    private const string IdField = "id";

    private readonly JsonProblemLog _log;
    private readonly ReadOnlyMemory<byte> _json;
    private readonly JsonSerializerOptions _options;
    private readonly NamedValueCheck _named;

    // The component being checked, or null for a record.
    private CheckedComponent? _component;

    // The line the id is on, or the first line if there isn't one.
    private int _idLine = 1;

    /// <summary>A validator for one file, whose problems go into <paramref name="log"/> and references into <paramref name="references"/>.</summary>
    public ContentValidator(JsonProblemLog log, ReadOnlyMemory<byte> json, JsonSerializerOptions options, IContentFiles files, List<ContentReference> references)
    {
        _log = log;
        _json = json;
        _options = options;
        _named = new NamedValueCheck(log, files, references);
    }

    /// <summary>How Super reads its JSON: with comments, and a comma after the last of a list.</summary>
    public static JsonReaderOptions Dialect { get; } = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    /// <summary>The record's id, if the file gave one.</summary>
    public string? Id { get; private set; }

    /// <summary>Checks a file that is one record.</summary>
    public void Check(Type type) => Check(type, string.Empty, top: true);

    /// <summary>Checks a component of an entity in a scene file.</summary>
    public void Check(CheckedComponent component)
    {
        _component = component;
        Check(component.Type.Written, component.Field, top: false);
    }

    private void Check(Type type, string field, bool top)
    {
        var reader = new Utf8JsonReader(_json.Span, Dialect);
        try
        {
            reader.Read();
            Value(ref reader, type, field, nullable: false, top);
            while (reader.Read())
            {
                // Reading on finds anything after the record, which isn't valid JSON.
            }
        }
        catch (JsonException error)
        {
            _log.NotJson(error);
        }
    }

    /// <summary>
    /// Checks the id of a file that is otherwise right: that there is one, and that no other file in
    /// <paramref name="ids"/>, by id, has it. Then it's added to them.
    /// </summary>
    public void CheckId(string path, Dictionary<string, string> ids)
    {
        if (Id is null)
        {
            _log.Report(_idLine, "id is missing");
        }
        else if (Id.Length == 0)
        {
            _log.Report(_idLine, "id must not be empty");
        }
        else if (!ids.TryAdd(Id, path))
        {
            _log.Report(_idLine, $"id {Id} is already used by {ids[Id]}");
        }
    }

    private void Value(ref Utf8JsonReader reader, Type type, string field, bool nullable, bool top = false)
    {
        if (Nullable.GetUnderlyingType(type) is { } inner)
        {
            type = inner;
            nullable = true;
        }

        if (reader.TokenType == JsonTokenType.Null)
        {
            if (!nullable)
            {
                _log.Wrong(ref reader, field, JsonLeafCheck.Word(type));
            }

            return;
        }

        if (_named.Check(ref reader, type, field))
        {
            return;
        }

        var info = _options.GetTypeInfo(type);
        switch (info.Kind)
        {
            case JsonTypeInfoKind.Object:
                Fields(ref reader, info, field, top);
                break;
            case JsonTypeInfoKind.Enumerable:
                Elements(ref reader, info, field);
                break;
            case JsonTypeInfoKind.Dictionary:
                Entries(ref reader, info, field);
                break;
            default:
                JsonLeafCheck.Leaf(ref reader, type, field, _log, _options.PropertyNamingPolicy!);
                break;
        }
    }

    private void Fields(ref Utf8JsonReader reader, JsonTypeInfo info, string field, bool top)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            _log.Wrong(ref reader, field, "an object");
            return;
        }

        int opened = _log.LineOf(reader.TokenStartIndex);
        var seen = new HashSet<string>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            Field(ref reader, info, field, top, seen);
        }

        RequireFields(info, field, seen, opened);
    }

    /// <summary>Checks one field of an object, from its name on.</summary>
    private void Field(ref Utf8JsonReader reader, JsonTypeInfo info, string field, bool top, HashSet<string> seen)
    {
        string name = reader.GetString()!;
        int line = _log.LineOf(reader.TokenStartIndex);
        reader.Read();
        var property = info.Properties.FirstOrDefault(candidate => candidate.Name == name);
        if (property is null)
        {
            if (!(top && name == SchemaField))
            {
                _log.Report(line, $"{JsonProblemLog.FieldPath(field, name)} is not a field of {NameOf(info.Type)}");
            }

            reader.Skip();
            return;
        }

        string path = _component is { JustValue: true } && field == _component.Field ? field : JsonProblemLog.FieldPath(field, name);
        Once(name, path, line, seen);
        if (top && name == IdField && reader.TokenType == JsonTokenType.String)
        {
            Id = reader.GetString();
            _idLine = line;
        }

        if (JsonLeafCheck.InRange(ref reader, FieldHints.Of(property).Range, path, _log))
        {
            Value(ref reader, property.PropertyType, path, property.IsSetNullable);
        }
    }

    /// <summary>
    /// Reports a name a component has twice, which would leave open which one counts. A catalog has always taken the last.
    /// </summary>
    private void Once(string name, string path, int line, HashSet<string> seen)
    {
        if (!seen.Add(name) && _component is not null)
        {
            _log.Report(line, $"{path} is there twice");
        }
    }

    /// <summary>Reports every field an object must have but didn't, on the line the object opened.</summary>
    private void RequireFields(JsonTypeInfo info, string field, HashSet<string> seen, int opened)
    {
        if (_component is { OnlyChanges: true })
        {
            return;
        }

        foreach (var property in info.Properties)
        {
            if (FieldHints.IsRequired(property) && !seen.Contains(property.Name))
            {
                _log.Report(opened, $"{JsonProblemLog.FieldPath(field, property.Name)} is missing");
            }
        }
    }

    private void Elements(ref Utf8JsonReader reader, JsonTypeInfo info, string field)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            _log.Wrong(ref reader, field, "a list");
            return;
        }

        int index = 0;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            Value(ref reader, info.ElementType!, $"{field}[{index}]", nullable: false);
            index++;
        }
    }

    private void Entries(ref Utf8JsonReader reader, JsonTypeInfo info, string field)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            _log.Wrong(ref reader, field, "an object");
            return;
        }

        var seen = new HashSet<string>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            string key = reader.GetString()!;
            string path = JsonProblemLog.FieldPath(field, key);
            Once(key, path, _log.LineOf(reader.TokenStartIndex), seen);
            reader.Read();
            Value(ref reader, info.ElementType!, path, nullable: false);
        }
    }

    /// <summary>What to call a type in a message: a component by its own name, whatever its fields are read into.</summary>
    private string NameOf(Type type) => type == _component?.Type.Written ? _component.Type.Type.Name : type.Name;
}
