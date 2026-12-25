namespace Super;

/// <summary>An entity of a scene as it's built.</summary>
/// <param name="Parent">Where its parent is in the plan, or -1 at the top of the scene.</param>
/// <param name="Components">What it's spawned with.</param>
/// <param name="Naming">The components that name entities, which are read once those are there.</param>
/// <param name="Path">Its path in the scene, from the top down.</param>
/// <param name="Written">Every component the files give it, by its name there.</param>
/// <param name="Holds">Whether it was given a transform of its own to hold its children, as the files give it none.</param>
internal sealed record PlannedEntity(int Parent, object[] Components, SceneComponent[] Naming, string Path, IReadOnlyDictionary<string, SceneComponent> Written, bool Holds);

/// <summary>A scene's entities in the order they're built, each parent before its children.</summary>
internal sealed class ScenePlan
{
    private readonly List<PlannedEntity> _entities = [];
    private readonly Dictionary<string, int> _places = new(StringComparer.Ordinal);

    public ScenePlan(IReadOnlyList<SceneEntity> entities)
    {
        Tops = entities.Count;
        foreach (var entity in entities)
        {
            Add(entity, string.Empty, -1);
        }
    }

    public IReadOnlyList<PlannedEntity> Entities => _entities;

    /// <summary>How many entities the scene has at its top.</summary>
    public int Tops { get; }

    /// <summary>Where the entity at a path is in the plan.</summary>
    public int PlaceOf(string path) => _places[path];

    /// <summary>Where the entity at a path is in the plan, or -1 when the scene has none there.</summary>
    public int Find(string path) => _places.GetValueOrDefault(path, -1);

    private void Add(SceneEntity entity, string under, int parent)
    {
        string path = ScenePath.Join(under, entity.Name);
        var written = entity.Components.Where(component => component.Value is not null).ToDictionary(component => component.Key, component => component.Value!, StringComparer.Ordinal);
        var known = written.Values.ToArray();
        var components = known.Select(component => component.Value).OfType<object>().ToList();
        // A child counts from its parent's transform and through it from the ones above, so a parent must have one.
        bool holds = entity.Children.Count > 0 && !components.Any(component => component is Transform);
        if (holds)
        {
            components.Add(Transform.Identity);
        }

        int place = _entities.Count;
        _places.Add(path, place);
        _entities.Add(new PlannedEntity(parent, [.. components], [.. known.Where(component => component.Value is null)], path, written, holds));
        foreach (var child in entity.Children)
        {
            Add(child, path, place);
        }
    }
}
