using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using System.Text.Json.Serialization.Metadata;

namespace Super;

/// <summary>Describes a record for editors, so they can offer autocomplete and mark mistakes as you type.</summary>
internal static class ContentSchema
{
    private const string Folder = ".schemas";

    /// <summary>What JSON Schema has no word for goes under this key, which other tools skip.</summary>
    private const string HintsKey = "x-super";

    private static readonly Dictionary<Type, string> Kinds = new()
    {
        [typeof(ModelRef)] = "modelRef",
        [typeof(Rig)] = "rig",
        [typeof(Vector3)] = "vector",
        [typeof(Curve)] = "curve",
        [typeof(Spline)] = "spline",
    };

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, NewLine = "\n" };

    /// <param name="catalogs">Every catalog that was loaded, for the folders a reference can point into.</param>
    public static string Text(Type type, JsonSerializerOptions options, IReadOnlyCollection<ICatalog> catalogs)
    {
        var schema = options.GetJsonSchemaAsNode(type, new JsonSchemaExporterOptions
        {
            TreatNullObliviousAsNonNullable = true,
            TransformSchemaNode = (context, node) => Describe(context, node, catalogs),
        });
        return schema.ToJsonString(Indented) + "\n";
    }

    /// <summary>Writes one schema, leaving the file alone if nothing changed so it doesn't show up as an edit.</summary>
    public static void Write(string root, string folder, Type type, JsonSerializerOptions options, IReadOnlyCollection<ICatalog> catalogs)
    {
        string path = Path.Combine(root, Folder, folder.Replace('/', '-') + ".schema.json");
        string text = Text(type, options, catalogs);
        if (File.Exists(path) && File.ReadAllText(path) == text)
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private static JsonNode Describe(JsonSchemaExporterContext context, JsonNode node, IReadOnlyCollection<ICatalog> catalogs)
    {
        node = DescribeValue(node, context.TypeInfo.Type, nullable: false, catalogs);
        if (node is not JsonObject described)
        {
            return node;
        }

        if (context.TypeInfo.Kind == JsonTypeInfoKind.Object)
        {
            DescribeObject(described, context.TypeInfo, top: context.Path.IsEmpty, catalogs);
        }
        else if (context.TypeInfo.ElementType is { } element)
        {
            DescribeElements(described, element, context.TypeInfo.Kind == JsonTypeInfoKind.Dictionary ? "additionalProperties" : "items", catalogs);
        }

        return node;
    }

    /// <summary>Describes a value of a type, wherever it is: a field, or one of a list.</summary>
    private static JsonNode DescribeValue(JsonNode node, Type type, bool nullable, IReadOnlyCollection<ICatalog> catalogs)
    {
        if (Nullable.GetUnderlyingType(type) is { } inner)
        {
            type = inner;
            nullable = true;
        }

        if (Written(type) is { } written)
        {
            node = Replace(node, written, nullable);
        }

        if (Kind(type) is { } kind && node is JsonObject described)
        {
            var hints = new JsonObject { ["kind"] = kind };
            if (IsRef(type))
            {
                hints["to"] = new JsonArray([.. Folders(type.GetGenericArguments()[0], catalogs)]);
            }

            described[HintsKey] = hints;
        }

        return node;
    }

    /// <summary>Says what a list or a dictionary holds, which .NET leaves out when the type has a converter of its own.</summary>
    private static void DescribeElements(JsonObject described, Type element, string key, IReadOnlyCollection<ICatalog> catalogs)
    {
        if (!described.ContainsKey(key) && DescribeValue(new JsonObject(), element, nullable: false, catalogs) is JsonObject { Count: > 0 } held)
        {
            described[key] = held;
        }
    }

    /// <summary>The folders that hold a type of record, in the same order every time.</summary>
    private static IEnumerable<JsonNode?> Folders(Type record, IReadOnlyCollection<ICatalog> catalogs) => catalogs
        .Where(catalog => catalog.RecordType == record)
        .Select(catalog => catalog.Folder)
        .Order(StringComparer.Ordinal)
        .Select(folder => (JsonNode?)JsonValue.Create(folder));

    /// <summary>Whether a type is a <see cref="Ref{T}"/>.</summary>
    public static bool IsRef(Type type) => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Ref<>);

    /// <summary>What an editor calls a type that needs a control of its own, such as a list of models to pick from. Null for any other.</summary>
    private static string? Kind(Type type) => IsRef(type) ? "ref" : Kinds.GetValueOrDefault(type);

    /// <summary>The schema of a type read by one of Super's own converters, which .NET can't describe. Null for any other.</summary>
    private static JsonObject? Written(Type type)
    {
        if (type == typeof(ModelRef) || type == typeof(Rig) || IsRef(type))
        {
            return new JsonObject { ["type"] = "string" };
        }

        if (type == typeof(Vector3))
        {
            return new JsonObject
            {
                ["type"] = "array",
                ["items"] = new JsonObject { ["type"] = "number" },
                ["minItems"] = 3,
                ["maxItems"] = 3,
            };
        }

        return null;
    }

    /// <summary>Puts a schema in place of the one .NET wrote, which knows only the field's default value.</summary>
    private static JsonObject Replace(JsonNode node, JsonObject written, bool nullable)
    {
        if (nullable)
        {
            written["type"] = new JsonArray(written["type"]!.DeepClone(), "null");
        }

        if (node is JsonObject before && before.TryGetPropertyValue("default", out var value))
        {
            written["default"] = value?.DeepClone();
        }

        return written;
    }

    private static void DescribeObject(JsonObject described, JsonTypeInfo info, bool top, IReadOnlyCollection<ICatalog> catalogs)
    {
        described["additionalProperties"] = false;
        if (described["properties"] is JsonObject fields)
        {
            foreach (var property in info.Properties)
            {
                if (fields[property.Name] is { } field)
                {
                    fields[property.Name] = DescribeField(field, property, info, catalogs);
                }
            }
        }

        if (top)
        {
            // Editors reject comments in .json files unless a schema says otherwise.
            described["allowComments"] = true;
            described["allowTrailingCommas"] = true;
            described["properties"]!.AsObject()["$schema"] = new JsonObject { ["type"] = "string" };
        }
    }

    /// <summary>
    /// Describes a field from the object it's in, and not when .NET hands the field over, because .NET skips an
    /// optional field of a type with a converter of its own. What its attributes say goes in JSON Schema's own words
    /// where it has them, and among the hints where it doesn't.
    /// </summary>
    private static JsonNode DescribeField(JsonNode node, JsonPropertyInfo property, JsonTypeInfo inside, IReadOnlyCollection<ICatalog> catalogs)
    {
        // A copy, since a node can't be put into its parent while it's still there.
        node = DescribeValue(node.DeepClone(), property.PropertyType, property.IsSetNullable, catalogs);
        if (node is not JsonObject described)
        {
            return node;
        }

        var hints = FieldHints.Of(property);
        if (hints.Label is { } label)
        {
            described["title"] = label;
        }

        if (hints.Description is { } description)
        {
            described["description"] = description;
        }

        hints.Range?.Describe(described);
        if (hints.Unit is { } unit)
        {
            Hint(described, "unit", unit);
        }

        if (hints.Group is { } group)
        {
            Hint(described, "group", group);
        }

        if (FieldCondition.Of(property, inside, property.Options) is { } condition)
        {
            Hint(described, "showIf", new JsonObject { ["field"] = condition.Field, ["is"] = new JsonArray([.. condition.Values]) });
        }

        return node;
    }

    /// <summary>Adds a hint to the ones a field already has.</summary>
    private static void Hint(JsonObject described, string name, JsonNode value)
    {
        if (described[HintsKey] is not JsonObject known)
        {
            known = [];
            described[HintsKey] = known;
        }

        known[name] = value;
    }
}
