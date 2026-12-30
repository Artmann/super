using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.Unicode;

namespace Super;

/// <summary>A key of an entity in a scene file with its value: a component, or a change to one in a placed scene.</summary>
/// <param name="Start">The byte of the file its value starts at.</param>
/// <param name="Length">How many bytes its value takes.</param>
internal readonly record struct WrittenComponent(string Key, int Line, int Start, int Length);

/// <summary>
/// The scene or prefab an entity places, by its name in the <see cref="SceneLibrary"/>, or null when what's there names
/// none, with the key and the line that say so.
/// </summary>
internal sealed record WrittenPlacing(string? Scene, string Key, int Line);

/// <summary>An entity as a scene file has it.</summary>
internal sealed class WrittenEntity(string name, int line)
{
    public string Name { get; } = name;

    /// <summary>The line its name is on.</summary>
    public int Line { get; } = line;

    /// <summary>The scene it places, or null for an entity of its own.</summary>
    public WrittenPlacing? Placing { get; set; }

    public List<WrittenComponent> Components { get; } = [];

    public List<WrittenEntity> Children { get; set; } = [];
}

/// <summary>
/// One scene file, split into its entities and their components with what's wrong with its shape written down. What's in
/// a component is left as it is, for the scene's own checks.
/// </summary>
internal sealed class SceneFile
{
    /// <summary>What places another scene, so no component can have the name.</summary>
    public const string SceneKey = "scene";

    /// <summary>What places a prefab, so no component can have the name.</summary>
    public const string PrefabKey = "prefab";

    /// <summary>What holds an entity's children, so no component can have the name.</summary>
    public const string ChildrenKey = "children";

    public const string EntitiesKey = "entities";

    private const string SchemaKey = "$schema";
    private const string EntitiesWord = "an object, with each entity under its name";

    private readonly ReadOnlyMemory<byte> _json;

    public SceneFile(string path, ReadOnlyMemory<byte> json, List<string> problems)
    {
        _json = json;
        Log = new JsonProblemLog(path, json.Span, problems);
        if (!Utf8.IsValid(json.Span))
        {
            // The reader takes such a file until a text of it is asked for, and then gives it with letters swapped.
            Log.Report(Log.LineOf(FirstWrongByte(json.Span)), "this file is not UTF-8 text. Save it as UTF-8");
            return;
        }

        var reader = new Utf8JsonReader(json.Span, ContentValidator.Dialect);
        try
        {
            reader.Read();
            Top(ref reader);
            while (reader.Read())
            {
                // Reading on finds anything after the scene, which isn't valid JSON.
            }
        }
        catch (JsonException error)
        {
            Log.NotJson(error);
        }
        catch (InvalidOperationException)
        {
            // The one thing the reader refuses only when a text is asked for: half of a letter that takes two escapes,
            // such as \ud800 alone. The reader is still on that text.
            Log.Report(Log.LineOf(reader.TokenStartIndex), "this text can't be read. It has half of a letter that is written as two \\u escapes");
        }
    }

    public JsonProblemLog Log { get; }

    /// <summary>Whether a key means something of the format's own, so no component can have the name.</summary>
    public static bool IsOwnKey(string key) => key is SceneKey or PrefabKey or ChildrenKey;

    public List<WrittenEntity> Entities { get; private set; } = [];

    /// <summary>The text of a component's value.</summary>
    public ReadOnlyMemory<byte> TextOf(WrittenComponent component) => _json.Slice(component.Start, component.Length);

    private void Top(ref Utf8JsonReader reader)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            Log.Wrong(ref reader, string.Empty, "an object");
            return;
        }

        int opened = Log.LineOf(reader.TokenStartIndex);
        bool found = false;
        bool schema = false;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            string key = reader.GetString()!;
            int line = Log.LineOf(reader.TokenStartIndex);
            reader.Read();
            if (key == EntitiesKey && !found)
            {
                found = true;
                Entities = ReadEntities(ref reader, string.Empty, EntitiesKey);
                continue;
            }

            if (key == SchemaKey && !schema)
            {
                schema = true;
            }
            else
            {
                Log.Report(line, key is EntitiesKey or SchemaKey ? $"{key} is there twice" : $"{key} is not a field of a scene. Its entities go under {EntitiesKey}");
            }

            reader.Skip();
        }

        if (!found)
        {
            Log.Report(opened, $"{EntitiesKey} is missing");
        }
    }

    /// <summary>Reads entities by name, with the reader on the value that holds them.</summary>
    /// <param name="under">The path of the entity they're children of, or nothing at the top.</param>
    /// <param name="field">What the messages call the value that holds them.</param>
    private List<WrittenEntity> ReadEntities(ref Utf8JsonReader reader, string under, string field)
    {
        var entities = new List<WrittenEntity>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            Log.Wrong(ref reader, field, EntitiesWord);
            return entities;
        }

        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            string name = reader.GetString()!;
            int line = Log.LineOf(reader.TokenStartIndex);
            reader.Read();
            string path = ScenePath.Join(under, name);
            if (NameProblem(names, name, path) is { } problem)
            {
                Log.Report(line, problem);
                reader.Skip();
                continue;
            }

            entities.Add(ReadEntity(ref reader, new WrittenEntity(name, line), path));
        }

        return entities;
    }

    private static string? NameProblem(HashSet<string> beside, string name, string path)
    {
        if (name.Length == 0)
        {
            return "an entity needs a name";
        }

        if (name.Contains(ScenePath.Between))
        {
            return $"{name} can't be an entity's name, because paths have a {ScenePath.Between} between names";
        }

        return beside.Add(name) ? null : $"{path} is there twice";
    }

    private WrittenEntity ReadEntity(ref Utf8JsonReader reader, WrittenEntity entity, string path)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            Log.Wrong(ref reader, path, "an object, with its components in it");
            return entity;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            string key = reader.GetString()!;
            int line = Log.LineOf(reader.TokenStartIndex);
            reader.Read();
            string? problem = !seen.Add(key) ? $"{path} has {key} twice"
                : key is SceneKey or PrefabKey && entity.Placing is not null ? $"{path} has both a {SceneKey} and a {PrefabKey}, and an entity can only place one"
                : KeyProblem(path, key);
            if (problem is not null)
            {
                Log.Report(line, problem);
                reader.Skip();
            }
            else if (key == ChildrenKey)
            {
                entity.Children = ReadEntities(ref reader, path, $"{path} {ChildrenKey}");
            }
            else if (key is SceneKey or PrefabKey)
            {
                entity.Placing = ReadPlacing(ref reader, path, key, line);
            }
            else
            {
                int start = (int)reader.TokenStartIndex;
                SkipChecked(ref reader);
                entity.Components.Add(new WrittenComponent(key, line, start, (int)reader.BytesConsumed - start));
            }
        }

        return entity;
    }

    /// <summary>
    /// Skips a component's value as <c>Skip</c> does, and reads each text in it that has an escape, so half of a letter
    /// in one is found here, where its line is known, and not when the component is made.
    /// </summary>
    private static void SkipChecked(ref Utf8JsonReader reader)
    {
        if (reader.TokenType is not (JsonTokenType.StartObject or JsonTokenType.StartArray))
        {
            ReadEscaped(ref reader);
            return;
        }

        int depth = reader.CurrentDepth;
        while (reader.Read() && reader.CurrentDepth > depth)
        {
            ReadEscaped(ref reader);
        }
    }

    private static void ReadEscaped(ref Utf8JsonReader reader)
    {
        if (reader.TokenType is JsonTokenType.String or JsonTokenType.PropertyName && reader.ValueIsEscaped)
        {
            reader.GetString();
        }
    }

    /// <summary>Where the first byte is that no UTF-8 text has there.</summary>
    private static int FirstWrongByte(ReadOnlySpan<byte> text)
    {
        int at = 0;
        while (at < text.Length && Rune.DecodeFromUtf8(text[at..], out _, out int taken) == OperationStatus.Done)
        {
            at += taken;
        }

        return at;
    }

    /// <summary>What's wrong with a key of an entity that has no name in it, or nothing before, after or between its slashes.</summary>
    private static string? KeyProblem(string path, string key)
    {
        if (!key.Split(ScenePath.Between).Contains(string.Empty))
        {
            return null;
        }

        return key.Length == 0
            ? $"{path} has a component with no name"
            : $"{path} has the key \"{key}\", which has a name missing. A change to a placed scene is an entity's path, a {ScenePath.Between} and a component";
    }

    private WrittenPlacing ReadPlacing(ref Utf8JsonReader reader, string path, string key, int line)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            Log.Wrong(ref reader, $"{path} {key}", $"text, the name of a {key} to place");
            return new WrittenPlacing(null, key, line);
        }

        string name = reader.GetString()!;
        if (key == PrefabKey)
        {
            return new WrittenPlacing(SceneNames.PrefabNamed(name), key, line);
        }

        if (SceneNames.IsPrefab(name))
        {
            Log.Report(line, $"{path} {key} {name} is a prefab. Place it with {PrefabKey}, and no extension");
            return new WrittenPlacing(null, key, line);
        }

        return new WrittenPlacing(name, key, line);
    }
}
