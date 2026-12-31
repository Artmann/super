using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Super;

/// <summary>Something of a running world that a scene file has no way to hold.</summary>
/// <param name="What">The component, or a field of it with its path, such as <c>model.texture</c>.</param>
/// <param name="Entities">How many entities it was left out of.</param>
internal sealed record CaptureGap(string What, string Why, int Entities);

/// <summary>
/// Writes the entities of a running world as a scene file, as they are at that moment. Every component is read back as
/// the file would be, so what a file can't hold is left out and told of, and the rest is a scene that opens.
/// </summary>
internal sealed class SceneCapture
{
    private const string NoWay = "can't be written in a scene file";

    private readonly SceneComponents _components;
    private readonly CaptureTree _tree;
    private readonly SceneWriter _writer;
    private readonly SingleComponent _reading;
    private readonly JsonSerializerOptions _shown;
    private readonly Dictionary<(string What, string Why), int> _gaps = [];

    /// <param name="only">The entity to write with what's under it, or null for all of them.</param>
    /// <param name="shown">What shows a component with all that it keeps, to compare one that was read back with.</param>
    private SceneCapture(World world, Scene? open, Content content, JsonSerializerOptions shown, Entity? only)
    {
        _components = content.Data.Scenes.Components;
        _tree = new CaptureTree(world, open, content, only);
        _shown = shown;
        var options = SceneJson.Options(content.Data.Options, _tree.At, content, _tree.PathOf);
        _writer = new SceneWriter(options);
        _reading = new SingleComponent(content, options);
    }

    /// <summary>The world, or one entity of it, as the text of a scene file, on one line, and what that leaves out.</summary>
    /// <exception cref="ContentException">The world is one that no scene file can hold, such as parents 40 deep.</exception>
    /// <inheritdoc cref="SceneCapture(World, Scene?, Content, JsonSerializerOptions, Entity?)"/>
    public static (string Text, IReadOnlyList<CaptureGap> Gaps) Of(World world, Scene? open, Content content, JsonSerializerOptions shown, Entity? only = null)
    {
        var capture = new SceneCapture(world, open, content, shown, only);
        byte[] text = capture.Write();
        var problems = new List<string>();
        _ = new SceneFile("scene", text, problems);
        if (problems.Count > 0)
        {
            throw new ContentException(problems);
        }

        return (Encoding.UTF8.GetString(text), [.. capture._gaps
            .Select(gap => new CaptureGap(gap.Key.What, gap.Key.Why, gap.Value))
            .OrderBy(gap => gap.What, StringComparer.Ordinal)]);
    }

    private byte[] Write()
    {
        foreach (var _ in _tree.All.Where(entity => entity.Path.Length == 0))
        {
            LeaveOut("parent", "goes round in a ring, so the entity has no place in a scene");
        }

        // All of them first, as one says whether another it names has to be there.
        var written = _tree.All.ToDictionary(entity => entity, Components);
        var scene = new JsonObject { [SceneFile.EntitiesKey] = Entities(_tree.Tops, written) };
        using var text = new MemoryStream();
        using (var json = new Utf8JsonWriter(text, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            scene.WriteTo(json);
        }

        return text.ToArray();
    }

    private static JsonObject Entities(IReadOnlyList<CapturedEntity> entities, Dictionary<CapturedEntity, JsonObject> written)
    {
        var all = new JsonObject();
        foreach (var entity in entities)
        {
            var json = written[entity];
            var children = Entities(entity.Children, written);
            if (children.Count > 0)
            {
                json.Add(SceneFile.ChildrenKey, children);
            }

            // One with nothing that a file can hold would only be a name.
            if (json.Count > 0 || entity.IsNamed)
            {
                all.Add(ScenePath.LastOf(entity.Path), json);
            }
        }

        return all;
    }

    private JsonObject Components(CapturedEntity entity)
    {
        var components = new JsonObject();
        foreach (object component in entity.Components)
        {
            // Which entity the parent is shows in where this one sits. Only a bone to ride on is written.
            if (component is Parent { Bone: null })
            {
                continue;
            }

            string name = LinkValues.NameOf(component.GetType())!;
            if (!_components.Types.TryGet(name, out var type))
            {
                LeaveOut(name, _components.Types.Unknown(name));
            }
            else if (type.Type != component.GetType())
            {
                LeaveOut(name, $"is {component.GetType().FullName}, and a scene file means {type.Type.FullName} by that name");
            }
            else if (Component(component, type) is { } json)
            {
                components.Add(name, json);
            }
        }

        return components;
    }

    /// <summary>A component's fields, or null when a file can't have it, which is noted.</summary>
    private JsonObject? Component(object component, SceneComponentType type)
    {
        var without = new List<string>();
        try
        {
            var json = _writer.Write(type, component, (field, why) =>
            {
                without.Add(field);
                LeaveOut($"{type.Name}.{field}", why);
            });
            if (_reading.Problem(Encoding.UTF8.GetBytes(json.ToJsonString()), type, onlyChanges: false) is { } problem)
            {
                LeaveOut(type.Name, problem);
                return null;
            }

            object again = _reading.Make(json, type);
            foreach (string field in type.Written == type.Type ? Lost(Shown(component), Shown(again), string.Empty) : [])
            {
                if (!without.Any(known => field == known || field.StartsWith(known + ".", StringComparison.Ordinal)))
                {
                    LeaveOut($"{type.Name}.{field}", NoWay);
                }
            }

            return json;
        }
        catch (Exception problem)
        {
            // Making a component runs the game's own code, which can throw anything. The rest of the world is still worth having.
            LeaveOut(type.Name, JsonProblemLog.Plain(problem.Message));
            return null;
        }
    }

    private JsonNode? Shown(object component) => JsonSerializer.SerializeToNode(component, _shown.GetTypeInfo(component.GetType()));

    /// <summary>The fields that aren't what they were, by their path. Angles and the like come back a little off.</summary>
    private static IEnumerable<string> Lost(JsonNode? before, JsonNode? after, string path)
    {
        if (before is JsonObject fields && after is JsonObject others)
        {
            return fields.Select(field => field.Key).Union(others.Select(field => field.Key))
                .SelectMany(name => Lost(fields[name], others[name], JsonProblemLog.FieldPath(path, name)));
        }

        return IsSame(before, after) ? [] : [path];
    }

    private static bool IsSame(JsonNode? before, JsonNode? after)
    {
        if (before is JsonArray items && after is JsonArray others && items.Count == others.Count)
        {
            return items.Zip(others).All(pair => IsSame(pair.First, pair.Second));
        }

        return before is JsonValue one && after is JsonValue other && one.TryGetValue(out double number) && other.TryGetValue(out double near)
            ? Math.Abs(number - near) <= 1e-3 * Math.Max(1.0, Math.Abs(number))
            : JsonNode.DeepEquals(before, after);
    }

    private void LeaveOut(string what, string why) => _gaps[(what, why)] = _gaps.GetValueOrDefault((what, why)) + 1;
}
