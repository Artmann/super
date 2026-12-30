using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Super;

/// <summary>
/// The lines a game's link sends: words with a space between them, one that has a space of its own in quotes as a JSON
/// string is, and a value as JSON at the end. Lines are gathered here and sent together.
/// </summary>
internal sealed class LinkLines
{
    /// <summary>Leaves letters of every language as they are, so a line stays readable.</summary>
    private static readonly JavaScriptEncoder Readable = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;

    private readonly ArrayBufferWriter<byte> _lines = new();

    // A value is written here first, so one that can't be written leaves nothing of itself on the line.
    private readonly ArrayBufferWriter<byte> _value = new();
    private readonly Utf8JsonWriter _json;

    public LinkLines() => _json = new Utf8JsonWriter(_value, new JsonWriterOptions { Encoder = Readable });

    /// <summary>What's written and not sent yet.</summary>
    public ReadOnlyMemory<byte> Written => _lines.WrittenMemory;

    /// <summary>A text as one word of a line: as it is, or in quotes when it couldn't be told from several.</summary>
    public static string Word(string text) =>
        text.Length > 0 && text[0] != '"' && !text.Any(letter => char.IsWhiteSpace(letter) || char.IsControl(letter)) ? text : Quoted(text);

    /// <summary>A text in quotes, on one line whatever is in it.</summary>
    public static string Quoted(string text) => $"\"{Readable.Encode(text)}\"";

    /// <summary>An entity as a line names it: its ID and which user of that ID it is, such as <c>#12.0</c>.</summary>
    public static string Id(Entity entity) => $"#{entity.Id}.{entity.Generation}";

    /// <summary>The entity a program names, such as <c>#12.0</c>, or null when the world has none.</summary>
    public static Entity? Find(World world, string name)
    {
        return name.StartsWith('#') && name[1..].Split('.') is [var id, var generation] && IsNumber(id, out int first) && IsNumber(generation, out int second)
            && new Entity(first, second) is var entity && world.IsAlive(entity)
            ? entity
            : null;

        static bool IsNumber(string text, out int number) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out number);
    }

    /// <summary>Why a request about an entity that <see cref="Find"/> didn't find is refused.</summary>
    public static string NoEntity(string name) => $"There's no entity {name} in the game.";

    public void Clear() => _lines.ResetWrittenCount();

    /// <summary>Adds a line that's whole already.</summary>
    public void Add(string line)
    {
        Text(line);
        End();
    }

    /// <summary>Adds a line about an entity, such as <c>destroy #12.0</c>.</summary>
    public void Add(string verb, Entity entity, string rest = "")
    {
        About(verb, entity);
        Text(rest);
        End();
    }

    /// <summary>
    /// Adds a line that gives a component's value. A value that can't be written says why in its place, as one bad
    /// component shouldn't hide the rest of the world.
    /// </summary>
    public void Set<T>(Entity entity, string component, in T value, JsonSerializerOptions options)
    {
        _value.ResetWrittenCount();
        _json.Reset();
        try
        {
            JsonSerializer.Serialize(_json, value, (JsonTypeInfo<T>)options.GetTypeInfo(typeof(T)));
            _json.Flush();
        }
        catch (Exception problem)
        {
            // It's the game's own type, read off the game's thread, so what it throws can be anything.
            _value.ResetWrittenCount();
            _json.Reset();
            _json.WriteStringValue($"<{typeof(T).Name} can't be shown: {problem.Message}>");
            _json.Flush();
        }

        About("set ", entity);
        Text(" ");
        Text(component);
        Text(" ");
        _lines.Write(_value.WrittenSpan);
        End();
    }

    private void About(string verb, Entity entity)
    {
        Text(verb);
        Span<byte> id = stackalloc byte[24];
        System.Text.Unicode.Utf8.TryWrite(id, null, $"#{entity.Id}.{entity.Generation}", out int length);
        _lines.Write(id[..length]);
    }

    private void Text(string text) => Encoding.UTF8.GetBytes(text, _lines);

    private void End() => _lines.Write("\n"u8);
}
