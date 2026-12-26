using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace Super;

/// <summary>
/// Writes components the way scene files have them, without the fields that are at their default. What a field holds that
/// no file can write is left out where the field has a default, and told of.
/// </summary>
/// <param name="options">What reads scene files, made to write the entities that components name too.</param>
internal sealed class SceneWriter(JsonSerializerOptions options)
{
    // What each field is written as at its default. One without a default isn't here.
    private readonly Dictionary<JsonPropertyInfo, JsonNode?> _defaults = [];
    private readonly HashSet<Type> _known = [];

    /// <summary>
    /// A component's fields. One that has a field it can't do without, with a value no file can write, throws a
    /// <see cref="NotSupportedException"/> that says so.
    /// </summary>
    /// <param name="leftOut">Told each field that's left out, by its path in the component, and why.</param>
    public JsonObject Write(SceneComponentType type, object component, Action<string, string> leftOut)
    {
        object? written = type.Written == type.Type ? component : FormOf(type).From(component);
        return written is null
            ? throw new NotSupportedException("was made in a way that only code can")
            : Fields(written, options.GetTypeInfo(type.Written), string.Empty, leftOut);
    }

    /// <summary>What writes a component whose fields in a file aren't its own.</summary>
    [UnconditionalSuppressMessage("Trimming", "IL2072",
        Justification = "Only the link of a game run from source on a desktop writes components, and that is never trimmed.")]
    public static IWrittenComponent FormOf(SceneComponentType type) => (IWrittenComponent)Activator.CreateInstance(type.Written)!;

    /// <summary>Whether reading a file fills the property, and it isn't one that only works something out.</summary>
    public static bool IsFilled(JsonPropertyInfo property) => property.Set is not null || property.AssociatedParameter is not null;

    private JsonObject Fields(object value, JsonTypeInfo info, string path, Action<string, string> leftOut)
    {
        FindDefaults(value, info);
        var fields = new JsonObject();
        foreach (var property in info.Properties.Where(IsFilled))
        {
            string field = JsonProblemLog.FieldPath(path, property.Name);
            bool hasDefault = _defaults.TryGetValue(property, out var usual);
            object? held = property.Get!(value);
            try
            {
                var written = Value(held, property, field, leftOut);
                if (!hasDefault || !JsonNode.DeepEquals(written, usual))
                {
                    fields.Add(property.Name, written);
                }
            }
            catch (Exception problem) when (IsUnwritable(problem))
            {
                string why = JsonProblemLog.Plain(problem.Message);
                if (FieldHints.IsRequired(property))
                {
                    throw new NotSupportedException($"needs {field}, which {why}", problem);
                }

                // An entity that was never set isn't one that's gone. One that may be null would be null.
                if (property.PropertyType != typeof(Entity) || !held!.Equals(default(Entity)))
                {
                    leftOut(field, why);
                }
            }
        }

        return fields;
    }

    private JsonNode? Value(object? value, JsonPropertyInfo property, string path, Action<string, string> leftOut)
    {
        if (value is null)
        {
            return null;
        }

        if (property.CustomConverter is DegreesConverter)
        {
            return JsonSerializer.SerializeToNode(Finite(MathF.Round(float.RadiansToDegrees((float)value), 3)), options.GetTypeInfo(typeof(float)));
        }

        var info = options.GetTypeInfo(value.GetType());
        return HasFields(info) ? Fields(value, info, path, leftOut) : JsonSerializer.SerializeToNode(value, info);
    }

    /// <summary>
    /// Whether the values of a type are written field by field. An object could hold itself, and one kind of value counts
    /// as a whole.
    /// </summary>
    public static bool HasFields(JsonTypeInfo info) => info.Kind == JsonTypeInfoKind.Object && info.Type.IsValueType && !ContentSchema.IsWhole(info.Type);

    private static float Finite(float number) => float.IsFinite(number) ? number : throw new NotSupportedException($"is {number}, and a file only has numbers");

    /// <summary>
    /// Finds what the fields of a type are when a file leaves them out, by reading a value with only the fields it must
    /// have. When one of those can't be written, the next value may do.
    /// </summary>
    private void FindDefaults(object value, JsonTypeInfo info)
    {
        if (_known.Contains(info.Type))
        {
            return;
        }

        try
        {
            var least = new JsonObject();
            foreach (var property in info.Properties.Where(FieldHints.IsRequired))
            {
                least.Add(property.Name, Value(property.Get!(value), property, string.Empty, static (_, _) => { }));
            }

            object blank = least.Deserialize(info)!;
            // An entity that's left out is the world's first, which one that names that entity means. So it's always written.
            foreach (var property in info.Properties.Where(property => IsFilled(property) && !FieldHints.IsRequired(property) && property.PropertyType != typeof(Entity)))
            {
                _defaults[property] = Value(property.Get!(blank), property, string.Empty, static (_, _) => { });
            }

            _known.Add(info.Type);
        }
        catch (Exception problem) when (IsUnwritable(problem))
        {
            // Every field is written then, whatever it is.
        }
    }

    /// <summary>Whether this is what writing a value throws that JSON or a file has no way to write.</summary>
    private static bool IsUnwritable(Exception problem) => problem is NotSupportedException or JsonException or ArgumentException;
}
