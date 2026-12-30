using System.Text.Json.Nodes;

namespace Super;

/// <summary>
/// The JSON schema of scene files: entities by name, with every component there is, Super's and the game's.
/// </summary>
internal static class SceneSchema
{
    // Where the parts are, for the pointers to them. A component is under one or both of the last two.
    private const string Definitions = "$defs";
    private const string Entities = "entities";
    private const string Entity = "entity";
    private const string Components = "components";
    private const string Changes = "changes";

    private const string Required = "required";
    private const string Properties = "properties";
    private const string Reference = "$ref";
    private const string EitherOf = "anyOf";

    public static string Text(SceneComponents reading, IReadOnlyCollection<ICatalog> catalogs)
    {
        // A component as a file must have it, and, for those with fields it must have, as one that changes a placed
        // scene's may have it, with any of them left out.
        var components = new JsonObject();
        var changes = new JsonObject();
        foreach (var type in reading.Types.All)
        {
            reading.RequireValid(type);
            var whole = Component(reading, type, catalogs);
            var changed = whole.DeepClone().AsObject();
            components[type.Name] = whole;
            if (LeaveOut(changed, type.Name))
            {
                changes[type.Name] = changed;
            }
        }

        return SchemaFile.Text(new JsonObject
        {
            ["type"] = "object",
            [Properties] = new JsonObject { [Entities] = PointerTo(Entities) },
            [Required] = new JsonArray(Entities),
            ["additionalProperties"] = false,
            [Definitions] = new JsonObject
            {
                [Entities] = new JsonObject
                {
                    ["type"] = "object",
                    ["propertyNames"] = new JsonObject { ["pattern"] = $"^[^{ScenePath.Between}]+$" },
                    ["additionalProperties"] = PointerTo(Entity),
                },
                [Entity] = OneEntity(components, changes),
                [Components] = components,
                [Changes] = changes,
            },
        });
    }

    /// <summary>
    /// An entity. It has every component by name, and by a path and a name to change one inside a placed scene. Without a
    /// placed scene there are no such paths, and every component must be whole.
    /// </summary>
    private static JsonObject OneEntity(JsonObject components, JsonObject changes)
    {
        var fields = new JsonObject { [SceneFile.SceneKey] = Placed(SceneFile.SceneKey), [SceneFile.PrefabKey] = Placed(SceneFile.PrefabKey), [SceneFile.ChildrenKey] = PointerTo(Entities) };
        var inside = new JsonObject();
        var whole = new JsonObject();
        foreach (var (name, _) in components)
        {
            string changed = $"{(changes.ContainsKey(name) ? Changes : Components)}/{name}";
            fields[name] = OrTakenOut(PointerTo(changed));
            inside[$"^([^{ScenePath.Between}]+{ScenePath.Between})+{name}$"] = OrTakenOut(PointerTo(changed));
            if (changes.ContainsKey(name))
            {
                whole[name] = PointerTo($"{Components}/{name}");
            }
        }

        return new JsonObject
        {
            ["type"] = "object",
            [Properties] = fields,
            ["patternProperties"] = inside,
            // Any other key is the path of an entity in the placed scene, which only null can follow, to take it out.
            ["additionalProperties"] = new JsonObject { ["type"] = "null" },
            ["not"] = new JsonObject { [Required] = new JsonArray(SceneFile.SceneKey, SceneFile.PrefabKey) },
            ["if"] = new JsonObject
            {
                ["not"] = new JsonObject { [EitherOf] = new JsonArray(Has(SceneFile.SceneKey), Has(SceneFile.PrefabKey)) },
            },
            ["then"] = new JsonObject
            {
                [Properties] = whole,
                ["propertyNames"] = new JsonObject { ["pattern"] = $"^[^{ScenePath.Between}]+$" },
                // With no placed scene there's nothing to take out, so nothing is null.
                ["patternProperties"] = new JsonObject { [string.Empty] = new JsonObject { ["not"] = new JsonObject { ["type"] = "null" } } },
            },
        };
    }

    /// <summary>What an entity with this key fits.</summary>
    private static JsonObject Has(string key) => new() { [Required] = new JsonArray(key) };

    /// <summary>The key that places another scene, or a prefab, where the entity is.</summary>
    /// <param name="kind">Which of the two, which is what the key is called too.</param>
    private static JsonObject Placed(string kind) => new()
    {
        ["type"] = "string",
        ["description"] = $"{(kind == SceneFile.PrefabKey ? "A prefab" : "Another scene")} to place here, by its name. The components beside it change only the values they write.",
        [ContentSchema.HintsKey] = new JsonObject { ["kind"] = kind },
    };

    /// <summary>A component, or null to take it out of a placed scene.</summary>
    private static JsonObject OrTakenOut(JsonObject component) => new() { ["anyOf"] = new JsonArray(component, new JsonObject { ["type"] = "null" }) };

    /// <summary>Whether a schema's type is an object, or a list of types with an object among them, as one that may be null has.</summary>
    private static bool IsObject(JsonNode? type) => type switch
    {
        JsonValue kind => kind.GetValue<string>() == "object",
        JsonArray kinds => kinds.Any(kind => kind is JsonValue one && one.GetValue<string>() == "object"),
        _ => false,
    };

    /// <summary>The schema of a component: its fields, or just its value for one that can be written so.</summary>
    private static JsonObject Component(SceneComponents reading, SceneComponentType type, IReadOnlyCollection<ICatalog> catalogs)
    {
        string place = $"#/{Definitions}/{Components}/{type.Name}";
        var fields = ContentSchema.Of(type.Written, reading.Options, catalogs);
        if (!reading.HasShortForm(type) || fields[Properties]!["value"] is not JsonObject value)
        {
            Repoint(fields, "#", place);
            return fields;
        }

        // An object is always the component's fields, so a value that is one is only written among them.
        if (IsObject(value["type"]))
        {
            Repoint(fields, "#", place);
            return fields;
        }

        var alone = value.DeepClone();
        Repoint(fields, "#", $"{place}/{EitherOf}/1");
        Repoint(alone, "#", $"{place}/{EitherOf}/1");
        return new JsonObject { [EitherOf] = new JsonArray(alone, fields) };
    }

    private static JsonObject PointerTo(string definition) => new() { [Reference] = $"#/{Definitions}/{definition}" };

    /// <summary>
    /// Moves the pointers in a schema that start with <paramref name="from"/> to where that is now. .NET points back into
    /// a type for one that holds itself, counting from the top of the schema it made.
    /// </summary>
    private static void Repoint(JsonNode? schema, string from, string to)
    {
        switch (schema)
        {
            case JsonObject described:
                foreach (var (key, value) in described.ToArray())
                {
                    if (key == Reference && value is JsonValue pointer && pointer.GetValue<string>() is { } place && place.StartsWith(from, StringComparison.Ordinal))
                    {
                        described[key] = to + place[from.Length..];
                    }
                    else
                    {
                        Repoint(value, from, to);
                    }
                }

                break;
            case JsonArray items:
                foreach (var item in items)
                {
                    Repoint(item, from, to);
                }

                break;
        }
    }

    /// <summary>
    /// Makes a component's schema one for changing some of its values, and says whether that made any difference. A list
    /// is replaced as a whole, so what's in it stays as it was.
    /// </summary>
    private static bool LeaveOut(JsonObject changed, string name)
    {
        if (!LeaveOutFields(changed))
        {
            return false;
        }

        Repoint(changed, $"#/{Definitions}/{Components}/{name}", $"#/{Definitions}/{Changes}/{name}");
        return true;
    }

    private static bool LeaveOutFields(JsonObject schema)
    {
        bool any = schema.Remove(Required);
        foreach (var (_, field) in schema[Properties] as JsonObject ?? [])
        {
            any |= field is JsonObject inner && LeaveOutFields(inner);
        }

        foreach (var form in schema[EitherOf] as JsonArray ?? [])
        {
            any |= form is JsonObject inner && LeaveOutFields(inner);
        }

        return any;
    }
}
