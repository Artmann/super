using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace Super;

/// <summary>
/// One reading of scene files: a scene, the scenes it places, and the ones those place. Everything wrong with any of
/// them is written down, each mistake once, in the file it's in.
/// </summary>
/// <param name="library">The scenes this is for, which knows the components and the files.</param>
/// <param name="trees">The scenes read so far, which this adds to.</param>
internal sealed class SceneLoad(SceneLibrary library, Dictionary<string, SceneTree> trees, List<string> problems, List<ContentReference> references)
{
    // The scenes being read, each placed by the one before it.
    private readonly List<string> _open = [];

    /// <summary>The scene with this name, which must be there, read with every scene it places.</summary>
    public SceneTree Read(string name)
    {
        if (trees.TryGetValue(name, out var known))
        {
            return known;
        }

        int before = problems.Count;
        var tree = new SceneTree(name);
        string path = SceneNames.PathOf(name);
        var file = new SceneFile(path, ContentJson.Read(library.Files, path), problems);
        if (SceneNames.IsPrefab(name) && problems.Count == before && file.Entities.Count != 1)
        {
            // It's one thing to place, which whatever places it then is.
            file.Log.Report(file.Entities is [_, var second, ..] ? second.Line : 1, file.Entities.Count == 0
                ? "this prefab has no entity, and it needs one at its top"
                : $"a prefab has one entity at its top, and this one has {file.Entities.Count}. Put them under one, as its children");
        }

        _open.Add(name);
        new SceneBody(library, this, file, references).ReadInto(tree);
        _open.RemoveAt(_open.Count - 1);
        tree.Broken |= problems.Count > before;
        trees.Add(name, tree);
        return tree;
    }

    /// <summary>The scene an entity places, or what's wrong with placing it.</summary>
    public (SceneTree? Tree, string? Problem) Place(string name)
    {
        if (SceneNames.IsPrefab(_open[^1]) && !SceneNames.IsPrefab(name))
        {
            return (null, $"places the scene {name}, and a prefab can only place prefabs");
        }

        if (SceneNames.Problem(library.Files, name) is { } missing)
        {
            return (null, missing);
        }

        int again = _open.IndexOf(name);
        return again < 0
            ? (Read(name), null)
            : (null, $"places {name} inside itself ({string.Join(" > ", _open.Skip(again).Append(name))}), which would never end");
    }
}

/// <summary>Turns one scene file into its entities, with those of the scenes it places in them.</summary>
internal sealed class SceneBody(SceneLibrary library, SceneLoad load, SceneFile file, List<ContentReference> references)
{
    private static readonly JsonDocumentOptions Dialect = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    private readonly SceneComponents _components = library.Components;
    private readonly JsonSerializerOptions _options = library.Components.Options;

    // What this file points at: records, for the content to look up, and its own entities.
    private readonly List<ContentReference> _pointed = [];

    // The entities this file took out of the scenes it places, to check that nothing left points at one.
    private readonly List<(string Path, int Line, string Field)> _takenOut = [];

    public void ReadInto(SceneTree tree)
    {
        foreach (var written in file.Entities)
        {
            tree.Entities.Add(Read(written, written.Name));
        }

        foreach (var pointed in _pointed.Where(pointed => pointed.Target == typeof(Entity)))
        {
            if (SceneEntity.Find(tree.Entities, pointed.Id, out bool unsure) is null && !unsure)
            {
                file.Log.Report(pointed.Place, $"{pointed.Field} points at {pointed.Id}, but the scene has no entity there");
            }
        }

        foreach (var (gone, line, field) in _takenOut)
        {
            foreach (var (holder, to) in Pointers(tree.Entities, string.Empty).Where(pointer => IsUnder(pointer.To, gone)))
            {
                file.Log.Report(line, $"{field} takes out {gone}, but {holder} points at {to}");
            }
        }

        references.AddRange(_pointed.Where(pointed => pointed.Target != typeof(Entity)));
        tree.Broken = tree.Entities.Any(IsUnsure);
    }

    private static bool IsUnsure(SceneEntity entity) => entity.Unsure || entity.Children.Any(IsUnsure);

    private SceneEntity Read(WrittenEntity written, string path)
    {
        var entity = written.Placing is { } placing ? Placed(placing, written.Name, path) : new SceneEntity(written.Name);
        foreach (var component in written.Components)
        {
            if (written.Placing is { } from && file.TextOf(component).Span.SequenceEqual("null"u8))
            {
                TakeOut(entity, component, from, path);
            }
            else if (Target(entity, component, written.Placing, path) is { } target)
            {
                Give(target, component, path, entity.Unsure);
            }
        }

        var placed = entity.Children.Select(child => child.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var child in written.Children)
        {
            string childPath = ScenePath.Join(path, child.Name);
            if (placed.Contains(child.Name))
            {
                file.Log.Report(child.Line, $"{childPath} is already in {written.Placing!.Scene}. To change it, write its path before the component, as in \"{child.Name}/model\"");
                continue;
            }

            entity.Children.Add(Read(child, childPath));
        }

        return entity;
    }

    /// <summary>
    /// What an entity that places a scene is: the scene's own top entity under a new name, or, when the scene has more
    /// than one, a new entity with all of them under it.
    /// </summary>
    private SceneEntity Placed(WrittenPlacing placing, string name, string path)
    {
        if (placing.Scene is null)
        {
            return new SceneEntity(name) { Unsure = true };
        }

        var (tree, problem) = load.Place(placing.Scene);
        if (tree is null)
        {
            file.Log.Report(placing.Line, $"{path} {placing.Key} {problem}");
            return new SceneEntity(name) { Unsure = true };
        }

        if (tree.Entities is [var top])
        {
            var copy = top.Copy(name, _options, pointed => IsUnder(pointed, top.Name) ? path + pointed[top.Name.Length..] : pointed);
            copy.Unsure |= tree.Broken;
            return copy;
        }

        var group = new SceneEntity(name) { Unsure = tree.Broken };
        group.Children.AddRange(tree.Entities.Select(entity => entity.Copy(entity.Name, _options, pointed => ScenePath.Join(path, pointed))));
        return group;
    }

    /// <summary>
    /// The entity a key is about: the one it's written in, or with a path before the component, one inside the scene
    /// placed there. Null when there's none, which is reported.
    /// </summary>
    private SceneEntity? Target(SceneEntity entity, WrittenComponent written, WrittenPlacing? placing, string path)
    {
        int end = written.Key.LastIndexOf(ScenePath.Between);
        if (end < 0)
        {
            return entity;
        }

        string inside = written.Key[..end];
        if (placing is null)
        {
            file.Log.Report(written.Line, $"{path} {written.Key} would change {inside} in a placed scene, but {path} places none");
            return null;
        }

        var target = SceneEntity.Find(entity.Children, inside, out bool unsure);
        if (target is null && !unsure && !entity.Unsure)
        {
            file.Log.Report(written.Line, $"{path} {written.Key} would change {inside}, but {placing.Scene} has no entity there");
        }

        return target;
    }

    /// <summary>
    /// Takes what a key set to null names out of the scene placed there: the entity at that path with its children, or
    /// when there's none, the component the key ends in.
    /// </summary>
    private void TakeOut(SceneEntity entity, WrittenComponent written, WrittenPlacing placing, string path)
    {
        string field = $"{path} {written.Key}";
        int end = written.Key.LastIndexOf(ScenePath.Between);
        string name = written.Key[(end + 1)..];
        bool unsure = entity.Unsure;
        var holder = entity;
        if (end >= 0)
        {
            holder = SceneEntity.Find(entity.Children, written.Key[..end], out bool inside);
            unsure |= inside;
        }

        if (holder?.Children.RemoveAll(child => child.Name == name) > 0)
        {
            _takenOut.Add((ScenePath.Join(path, written.Key), written.Line, field));
        }
        else if (holder?.Components.Remove(name) != true && !unsure)
        {
            file.Log.Report(written.Line, $"{field} would take out {written.Key}, but {placing.Scene} has no entity or component there");
        }
    }

    /// <summary>Every path a component in these entities names an entity by, with the entity and component that names it.</summary>
    private IEnumerable<(string Holder, string To)> Pointers(IReadOnlyList<SceneEntity> entities, string under)
    {
        foreach (var entity in entities)
        {
            string path = ScenePath.Join(under, entity.Name);
            foreach (var (name, component) in entity.Components)
            {
                // Only a component that names an entity is kept unmade.
                if (component is not { Value: null })
                {
                    continue;
                }

                var named = new List<string>();
                ScenePath.Change(component.Json, component.Type.Written, _options, to =>
                {
                    named.Add(to);
                    return to;
                });
                foreach (string to in named)
                {
                    yield return ($"{path} {name}", to);
                }
            }

            foreach (var pointer in Pointers(entity.Children, path))
            {
                yield return pointer;
            }
        }
    }

    /// <summary>Puts a component on an entity, or changes the one a placed scene gave it.</summary>
    /// <param name="unsure">Whether a mistake in the placed scene may be why the entity has no such component to change.</param>
    private void Give(SceneEntity entity, WrittenComponent written, string path, bool unsure)
    {
        string name = written.Key[(written.Key.LastIndexOf(ScenePath.Between) + 1)..];
        string field = $"{path} {written.Key}";
        if (SceneFile.IsOwnKey(name))
        {
            file.Log.Report(written.Line, $"{field} can't be changed from outside its scene. Only components can");
            return;
        }

        if (!_components.Types.TryGet(name, out var type))
        {
            file.Log.Report(written.Line, $"{field} {_components.Types.Unknown(name)}");
            return;
        }

        bool changes = entity.Components.TryGetValue(name, out var under) || unsure;
        entity.Components[name] = Component(written, type, field, changes, under);
    }

    /// <summary>Whether a path is an entity's own or one below it. One that's neither is a mistake its own file has noted.</summary>
    private static bool IsUnder(string path, string entity) =>
        path.StartsWith(entity, StringComparison.Ordinal) && (path.Length == entity.Length || path[entity.Length] == ScenePath.Between);

    /// <summary>Reads and checks a component. Null when something is wrong with it, or with the one it changes.</summary>
    private SceneComponent? Component(WrittenComponent written, SceneComponentType type, string field, bool changes, SceneComponent? under)
    {
        _components.RequireValid(type);
        var (text, lead) = Whole(file.TextOf(written), type);
        var log = file.Log.Part(written.Start, lead);
        new ContentValidator(log, text, _options, library.Files, _pointed).Check(new CheckedComponent(type, field, changes, JustValue: lead > 0));
        if (!log.Passed)
        {
            return null;
        }

        var json = JsonNode.Parse(text.Span, null, Dialect)!.AsObject();
        if (changes)
        {
            if (under is null)
            {
                return null;
            }

            json = Over(under.Json, json, _options.GetTypeInfo(type.Written));
            // Both parts are right, but what neither writes may still be missing.
            log = file.Log.AllOn(written.Line);
            new ContentValidator(log, JsonSerializer.SerializeToUtf8Bytes(json, _options.GetTypeInfo(typeof(JsonObject))), _options, library.Files, []).Check(new CheckedComponent(type, field));
            if (!log.Passed)
            {
                return null;
            }
        }

        return Made(json, type, written.Line, field);
    }

    private SceneComponent? Made(JsonObject json, SceneComponentType type, int line, string field)
    {
        bool names = ScenePath.Change(json, type.Written, _options, path => path);
        try
        {
            object value = _components.Make(type, json);
            // An animator or a camera rig is one object that moves, so each copy of the scene makes its own.
            return new SceneComponent(type, json, names || value is Animated or OnRig ? null : value);
        }
        catch (Exception error) when (error is JsonException or ArgumentException or ContentException or InvalidOperationException { Source: "System.Text.Json" or "System.Text.Json.Rethrowable" })
        {
            // A value that checks itself, such as a curve with keys out of order, or a sound that can't be decoded.
            file.Log.Report(line, $"{field}: {JsonProblemLog.Plain(error.Message)}");
            return null;
        }
        catch (Exception error) when (library.Content.Mistakes.Noted)
        {
            // A mistake in the component's own code, which stops the game in play. A check says where it was and goes on.
            file.Log.Report(line, $"{field}: {error.GetType().Name}: {error.Message}");
            return null;
        }
    }

    /// <summary>
    /// A component's text as an object with its fields. One with a field called value can be written as just that value,
    /// such as a model by its name, and gets the rest put round it here, <c>Lead</c> bytes of it in front.
    /// </summary>
    private (ReadOnlyMemory<byte> Text, int Lead) Whole(ReadOnlyMemory<byte> text, SceneComponentType type)
    {
        bool isObject = text.Span[0] == (byte)'{';
        if (isObject || !_components.HasShortForm(type))
        {
            return (text, 0);
        }

        var start = "{\"value\":"u8;
        byte[] whole = [.. start, .. text.Span, (byte)'}'];
        return (whole, start.Length);
    }

    /// <summary>
    /// Lays the values a file writes over the ones a placed scene has. An object with fields of its own is gone into, so
    /// the fields that aren't written stay. Anything else is replaced as a whole.
    /// </summary>
    private JsonObject Over(JsonObject under, JsonObject written, JsonTypeInfo info)
    {
        var result = under.DeepClone().AsObject();
        foreach (var (name, value) in written)
        {
            var type = info.Properties.First(property => property.Name == name).PropertyType;
            var inner = _options.GetTypeInfo(Nullable.GetUnderlyingType(type) ?? type);
            result[name] = value is JsonObject changed && under[name] is JsonObject known && inner.Kind == JsonTypeInfoKind.Object && !ContentSchema.IsWhole(inner.Type)
                ? Over(known, changed, inner)
                : value?.DeepClone();
        }

        return result;
    }
}
