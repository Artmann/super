using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace Super;

/// <summary>
/// The paths scene files name entities by: the names from the top of the scene down, such as <c>door/handle</c>.
/// </summary>
internal static class ScenePath
{
    /// <summary>What's between two names.</summary>
    public const char Between = '/';

    public static string Join(string path, string name) => path.Length > 0 ? $"{path}{Between}{name}" : name;

    /// <summary>The last name of a path, which is the entity's own.</summary>
    public static string LastOf(string path) => path[(path.LastIndexOf(Between) + 1)..];

    /// <summary>
    /// Runs every entity path in a value through <paramref name="change"/>, in place, and says whether there was any.
    /// The value is one the type's checks have passed.
    /// </summary>
    [UnconditionalSuppressMessage("Trimming", "IL2026",
        Justification = "Only a text takes another text's place, which needs no type looked up.")]
    public static bool Change(JsonNode? value, Type type, JsonSerializerOptions options, Func<string, string> change)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (value is null)
        {
            return false;
        }

        if (type == typeof(Entity))
        {
            value.ReplaceWith(change(value.GetValue<string>()));
            return true;
        }

        bool any = false;
        foreach (var (part, partType) in Parts(value, options.GetTypeInfo(type)))
        {
            any |= Change(part, partType, options, change);
        }

        return any;
    }

    /// <summary>The values in a value, with their types. They're a copy, since a changed one takes the old one's place.</summary>
    private static (JsonNode? Value, Type Type)[] Parts(JsonNode value, JsonTypeInfo info) => value switch
    {
        JsonObject fields when info.Kind == JsonTypeInfoKind.Object => [.. info.Properties.Select(property => (fields[property.Name], property.PropertyType))],
        JsonObject entries when info.ElementType is { } element => [.. entries.Select(entry => (entry.Value, element))],
        JsonArray items when info.ElementType is { } element => [.. items.Select(item => (item, element))],
        _ => [],
    };
}
