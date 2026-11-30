using System.Text.Json;
using System.Text.Json.Nodes;

namespace Super.Cook;

/// <summary>
/// Works out how each source is cooked from the <c>cook.json</c> rules above it and its sidecar. Build one per cook run:
/// every <c>cook.json</c> and sidecar in the roots is read and checked once, in the constructor, and its problems land in
/// <see cref="Problems"/> once, whether or not any rule matches a file.
/// </summary>
public sealed class CookSettings
{
    private static readonly JsonDocumentOptions Lenient = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <param name="Folder">The folder of the <c>cook.json</c> it's in, such as <c>models/</c>, or empty at the root.</param>
    private sealed record Rule(string Match, bool? Cook, IReadOnlyDictionary<string, JsonObject> Cookers, string Folder);

    private readonly Dictionary<(ISourceRoot Root, string Name), IReadOnlyList<Rule>> _rules = new();
    private readonly Dictionary<(ISourceRoot Root, string Name), JsonObject> _sidecars = new();
    private readonly List<CookProblem> _problems = [];
    private readonly IReadOnlySet<string> _cookerIds;
    private readonly IReadOnlyDictionary<string, IReadOnlyList<SettingsList>> _lists;

    /// <param name="roots">Every root being cooked. A <c>cook.json</c> in one root never touches another.</param>
    /// <param name="cookerIds">The rule keys allowed besides <c>match</c> and <c>cook</c>.</param>
    /// <param name="lists">For each cooker id, the settings whose lists add up rather than replace. None when missing.</param>
    public CookSettings(IReadOnlyList<ISourceRoot> roots, IReadOnlySet<string> cookerIds,
        IReadOnlyDictionary<string, IReadOnlyList<SettingsList>>? lists = null)
    {
        _cookerIds = cookerIds;
        _lists = lists ?? new Dictionary<string, IReadOnlyList<SettingsList>>();
        foreach (var root in roots)
        {
            foreach (string name in root.Files().Order(StringComparer.Ordinal))
            {
                if (name == "cook.json" || name.EndsWith("/cook.json", StringComparison.Ordinal))
                {
                    LoadRules(root, name);
                }
                else if (Sources.IsSidecar(name))
                {
                    LoadSidecar(root, name);
                }
            }
        }
    }

    /// <summary>Mistakes in the settings files, each reported once.</summary>
    public IReadOnlyList<CookProblem> Problems => _problems;

    /// <summary>
    /// Merges the rules of every <c>cook.json</c> from the root down to the file's folder, then lays the sidecar over the top.
    /// A later rule beats an earlier one and a deeper file beats a shallower one. Settings merge per key, except the
    /// cooker's <see cref="ICooker.SettingsLists"/>, whose lists add up with the nearest first and their paths rewritten
    /// from the file's folder.
    /// </summary>
    /// <returns>Whether to cook the file, and the settings under <paramref name="cookerId"/>.</returns>
    public (bool Cook, JsonObject Settings) For(SourceFile file, string cookerId)
    {
        bool cook = true;
        var settings = new JsonObject();
        var lists = _lists.GetValueOrDefault(cookerId) ?? [];
        var layers = new Dictionary<string, List<JsonArray>>();
        foreach (var rule in MatchingRules(file))
        {
            if (rule.Cook is { } on)
            {
                cook = on;
            }

            if (rule.Cookers.TryGetValue(cookerId, out var values))
            {
                Overlay(settings, values, lists, layers, SettingsPaths.Climb(rule.Folder, file.Name));
            }
        }

        if (_sidecars.TryGetValue((file.Root, file.Name + ".cook.json"), out var sidecar))
        {
            Overlay(settings, sidecar, lists, layers, "");
        }

        foreach (var (key, added) in layers)
        {
            // The nearest first: the sidecar's, then the deepest cook.json's, and a later rule's before an earlier one's.
            var all = new JsonArray();
            for (int i = added.Count - 1; i >= 0; i--)
            {
                foreach (var item in added[i])
                {
                    all.Add(item?.DeepClone());
                }
            }

            settings[key] = all;
        }

        return (cook, settings);
    }

    /// <summary>
    /// Lays <paramref name="top"/> over <paramref name="target"/> per key. A list setting's array is kept aside in
    /// <paramref name="layers"/>, its paths led up by <paramref name="climb"/>, to add up later. One that isn't an array
    /// replaces what came before, and the cooker reports it.
    /// </summary>
    private static void Overlay(JsonObject target, JsonObject top, IReadOnlyList<SettingsList> lists,
        Dictionary<string, List<JsonArray>> layers, string climb)
    {
        foreach (var (key, value) in top)
        {
            if (lists.FirstOrDefault(list => list.Key == key) is not { } list)
            {
                target[key] = value?.DeepClone();
            }
            else if (value is JsonArray items)
            {
                if (!layers.TryGetValue(key, out var added))
                {
                    layers[key] = added = [];
                }

                added.Add(SettingsPaths.Rebased(items, list.PathFields, climb));
            }
            else
            {
                layers.Remove(key);
                target[key] = value?.DeepClone();
            }
        }
    }

    /// <summary>
    /// The rules whose glob matches <paramref name="file"/>, from the root's <c>cook.json</c> down to the one in the file's
    /// folder, each file's rules in their order. Each glob matches the file's path from that <c>cook.json</c>'s folder.
    /// </summary>
    private IEnumerable<Rule> MatchingRules(SourceFile file)
    {
        string[] parts = file.Name.Split('/');
        string folder = "";
        for (int depth = 0; depth < parts.Length; depth++)
        {
            if (_rules.TryGetValue((file.Root, folder + "cook.json"), out var rules))
            {
                string relative = string.Join('/', parts.Skip(depth));
                foreach (var rule in rules.Where(rule => Glob.Matches(rule.Match, relative)))
                {
                    yield return rule;
                }
            }

            if (depth < parts.Length - 1)
            {
                folder += parts[depth] + "/";
            }
        }
    }

    private void LoadRules(ISourceRoot root, string name)
    {
        string where = Sources.Describe(root, name);
        if (ReadObject(root, name) is not { } obj)
        {
            return;
        }

        var rules = new List<Rule>();
        _rules[(root, name)] = rules;
        if (obj["rules"] is null)
        {
            return;
        }

        if (obj["rules"] is not JsonArray array)
        {
            Report(where, null, "\"rules\" must be an array.");
            return;
        }

        foreach (var node in array)
        {
            if (ReadRule(where, node, name[..^"cook.json".Length]) is { } rule)
            {
                rules.Add(rule);
            }
        }
    }

    /// <summary>One rule of a <c>cook.json</c>, or null when it has no <c>match</c> glob. A key that's wrong is reported and left out.</summary>
    private Rule? ReadRule(string where, JsonNode? node, string folder)
    {
        if (node is not JsonObject rule || rule["match"] is not JsonValue matchValue || !matchValue.TryGetValue<string>(out var match))
        {
            Report(where, null, "A rule needs a \"match\" glob.");
            return null;
        }

        bool? cook = null;
        var cookers = new Dictionary<string, JsonObject>();
        foreach (var (key, value) in rule)
        {
            if (key == "match")
            {
                continue;
            }

            if (key == "cook")
            {
                cook = ReadCook(where, match, value) ?? cook;
            }
            else if (ReadCookerSettings(where, match, key, value) is { } values)
            {
                cookers[key] = values;
            }
        }

        return new Rule(match, cook, cookers, folder);
    }

    /// <summary>A rule's <c>cook</c>, or null, reported, when it isn't true or false.</summary>
    private bool? ReadCook(string where, string match, JsonNode? value)
    {
        if (value is JsonValue flag && flag.TryGetValue<bool>(out bool on))
        {
            return on;
        }

        Report(where, null, $"\"cook\" in the rule \"{match}\" must be true or false.");
        return null;
    }

    /// <summary>A rule's settings for the cooker <paramref name="key"/>, or null, reported, when there's no such cooker or they aren't an object.</summary>
    private JsonObject? ReadCookerSettings(string where, string match, string key, JsonNode? value)
    {
        if (!_cookerIds.Contains(key))
        {
            Report(where, null,
                $"Unknown key \"{key}\" in the rule \"{match}\". Expected match, cook or one of: {string.Join(", ", _cookerIds.Order(StringComparer.Ordinal))}.");
            return null;
        }

        if (value is JsonObject values)
        {
            return values;
        }

        Report(where, null, $"\"{key}\" in the rule \"{match}\" must be an object.");
        return null;
    }

    private void LoadSidecar(ISourceRoot root, string name)
    {
        if (ReadObject(root, name) is { } obj)
        {
            _sidecars[(root, name)] = obj;
        }
    }

    private void Report(string file, int? line, string message)
    {
        _problems.Add(new CookProblem(file, line, message, true));
    }

    /// <summary>Reads a settings file. One that isn't an object is reported and treated as missing.</summary>
    private JsonObject? ReadObject(ISourceRoot root, string name)
    {
        string where = Sources.Describe(root, name);
        byte[] bytes;
        try
        {
            bytes = root.Read(name);
        }
        catch (FileNotFoundException)
        {
            return null;
        }

        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            bytes = bytes[3..];
        }

        try
        {
            if (JsonNode.Parse(bytes, null, Lenient) is JsonObject obj)
            {
                return obj;
            }

            Report(where, null, "The settings must be a JSON object.");
        }
        catch (JsonException exception)
        {
            int? line = exception.LineNumber is { } n ? (int)n + 1 : null;
            Report(where, line, $"Can't read the settings: {exception.Message}");
        }

        return null;
    }
}
