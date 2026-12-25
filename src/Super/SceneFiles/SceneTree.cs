using System.Text.Json;
using System.Text.Json.Nodes;

namespace Super;

/// <summary>A component of an entity in a scene, whole and checked.</summary>
/// <param name="Json">What the files write for it, for a scene placing this one to change.</param>
/// <param name="Value">The component itself, or null when it names entities, which are made anew with every copy of the scene.</param>
internal sealed record SceneComponent(SceneComponentType Type, JsonObject Json, object? Value);

/// <summary>An entity of a scene, with everything the scenes it places give it.</summary>
internal sealed class SceneEntity(string name)
{
    public string Name { get; } = name;

    /// <summary>Its components by name. One with a mistake in it has none here, just its name.</summary>
    public Dictionary<string, SceneComponent?> Components { get; } = new(StringComparer.Ordinal);

    public List<SceneEntity> Children { get; } = [];

    /// <summary>Whether it's from a scene with a mistake in it, so what it lacks may be there once that's right.</summary>
    public bool Unsure { get; set; }

    /// <summary>
    /// The entity at a path from these down, or null when there's none. <paramref name="unsure"/> is whether a mistake
    /// that's already reported may be why there's none.
    /// </summary>
    public static SceneEntity? Find(IReadOnlyList<SceneEntity> entities, string path, out bool unsure)
    {
        SceneEntity? found = null;
        unsure = false;
        foreach (string name in path.Split(ScenePath.Between))
        {
            found = entities.FirstOrDefault(entity => entity.Name == name);
            if (found is null)
            {
                return null;
            }

            unsure |= found.Unsure;
            entities = found.Children;
        }

        return found;
    }

    /// <summary>A copy to change, with every entity path in it run through <paramref name="move"/>.</summary>
    public SceneEntity Copy(string name, JsonSerializerOptions options, Func<string, string> move)
    {
        var copy = new SceneEntity(name) { Unsure = Unsure };
        foreach (var (key, component) in Components)
        {
            copy.Components.Add(key, component is { Value: null } ? Moved(component, options, move) : component);
        }

        copy.Children.AddRange(Children.Select(child => child.Copy(child.Name, options, move)));
        return copy;
    }

    /// <summary>
    /// A copy with every component made again from what the files wrote, for when the game has let go of a model or a
    /// texture that one of them may name.
    /// </summary>
    public SceneEntity Remade(SceneComponents components)
    {
        var copy = new SceneEntity(Name) { Unsure = Unsure };
        foreach (var (key, component) in Components)
        {
            copy.Components.Add(key, component is { Value: not null } ? component with { Value = components.Make(component.Type, component.Json) } : component);
        }

        copy.Children.AddRange(Children.Select(child => child.Remade(components)));
        return copy;
    }

    private static SceneComponent Moved(SceneComponent component, JsonSerializerOptions options, Func<string, string> move)
    {
        var json = component.Json.DeepClone().AsObject();
        ScenePath.Change(json, component.Type.Written, options, move);
        return component with { Json = json };
    }
}

/// <summary>A scene as its file and the scenes it places say, ready to be built any number of times.</summary>
internal sealed class SceneTree(string name)
{
    private ScenePlan? _plan;

    public string Name { get; } = name;

    public List<SceneEntity> Entities { get; } = [];

    /// <summary>Whether there's a mistake in its file or in one it places.</summary>
    public bool Broken { get; set; }

    /// <summary>The same scene with its components made again from what the files wrote.</summary>
    public SceneTree Remade(SceneComponents components)
    {
        var tree = new SceneTree(Name) { Broken = Broken };
        tree.Entities.AddRange(Entities.Select(entity => entity.Remade(components)));
        return tree;
    }

    /// <summary>The scene laid out for building. It's worked out once.</summary>
    public ScenePlan Plan => _plan ??= new ScenePlan(Entities);
}
