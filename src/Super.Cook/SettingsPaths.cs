using System.Text.Json.Nodes;

namespace Super.Cook;

/// <summary>
/// Leads the paths in a <c>cook.json</c>'s list settings, written from its own folder, up to the folder of the source they
/// reach, so a cooker reads every path from its source's folder as it does a sidecar's.
/// </summary>
internal static class SettingsPaths
{
    /// <summary>The <c>../</c> that lead from <paramref name="name"/>'s folder up to <paramref name="folder"/>, which holds it.</summary>
    public static string Climb(string folder, string name)
    {
        int levels = name.Count(c => c == '/') - folder.Count(c => c == '/');
        return string.Concat(Enumerable.Repeat("../", levels));
    }

    /// <summary>A copy of <paramref name="items"/> with each path in <paramref name="fields"/> led by <paramref name="climb"/>.</summary>
    public static JsonArray Rebased(JsonArray items, IReadOnlyList<string> fields, string climb)
    {
        var copy = (JsonArray)items.DeepClone();
        if (climb.Length == 0)
        {
            return copy;
        }

        foreach (var item in copy)
        {
            foreach (string field in fields)
            {
                RebaseField(item, field.Split('.'), climb);
            }
        }

        return copy;
    }

    private static void RebaseField(JsonNode? node, string[] steps, string climb)
    {
        for (int i = 0; i < steps.Length - 1; i++)
        {
            node = (node as JsonObject)?[steps[i]];
        }

        if (node is not JsonObject parent || parent[steps[^1]] is not { } value)
        {
            return;
        }

        if (value is JsonArray paths)
        {
            for (int i = 0; i < paths.Count; i++)
            {
                if (Led(paths[i], climb) is { } led)
                {
                    paths[i] = led;
                }
            }
        }
        else if (Led(value, climb) is { } led)
        {
            parent[steps[^1]] = led;
        }
    }

    // A path led up by climb, or null for what isn't a path from a folder: not a string, rooted, or a name such as "*0"
    // for an image inside the model file.
    private static string? Led(JsonNode? value, string climb)
    {
        if (value is not JsonValue text || !text.TryGetValue<string>(out var path) || path.Length == 0
            || path[0] is '/' or '\\' or '*' || Path.IsPathRooted(path))
        {
            return null;
        }

        return climb + path;
    }
}
