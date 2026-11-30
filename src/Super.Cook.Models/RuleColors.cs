using System.Text.Json.Nodes;

namespace Super.Cook.Models;

/// <summary>
/// Palette names in a model's material rules, its own and each part's, such as <c>"color": "grass"</c>, turned into their
/// numbers before the settings are read. See <see cref="CookPalette"/>.
/// </summary>
internal static class RuleColors
{
    // A rule's colours, as light, and its wear and dirt colours, as written, by their palette names.
    private static readonly (string[] Steps, bool Linear)[] Fields =
    [
        (["color"], true), (["emissiveColor"], true), (["toon", "rim"], true), (["wear", "color"], false), (["dirt", "color"], false),
    ];

    /// <summary>The model's settings with their palette names made numbers, or null when a name couldn't be, which is reported.</summary>
    public static ModelSettings? Settings(CookInput input, CookOutput output)
    {
        var palette = new CookPalette(input, message => output.Error($"{input.Name}: {message}"));
        var lists = new List<(JsonNode? Materials, string Where)> { (input.Settings["materials"], "") };
        if (input.Settings["parts"] is JsonObject parts)
        {
            lists.AddRange(parts.Select(part => ((part.Value as JsonObject)?["materials"], $"part {part.Key}: ")));
        }

        foreach (var (materials, where) in lists)
        {
            if (materials is JsonArray rules && !rules.OfType<JsonObject>().All(rule => Name(palette, rule, where)))
            {
                return null;
            }
        }

        return input.SettingsAs<ModelSettings>();
    }

    private static bool Name(CookPalette palette, JsonObject rule, string where)
    {
        string match = rule["match"] is JsonValue value && value.TryGetValue<string>(out var text) ? text : "";
        foreach (var (steps, linear) in Fields)
        {
            var parent = steps.Length == 1 ? rule : rule[steps[0]] as JsonObject;
            if (parent is not null && !palette.Resolve(parent, steps[^1], linear, $"{where}material rule \"{match}\": "))
            {
                return false;
            }
        }

        return true;
    }
}
