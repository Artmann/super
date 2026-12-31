using System.Text.Json;

namespace Super;

/// <summary>An entity of a running world on its way into a scene file.</summary>
internal sealed class CapturedEntity(Entity entity, object[] components)
{
    public Entity Entity { get; } = entity;

    /// <summary>What it has, but for what the engine keeps for itself.</summary>
    public object[] Components { get; } = components;

    public List<CapturedEntity> Children { get; } = [];

    /// <summary>Its path in the file, whose last name is its own.</summary>
    public string Path { get; set; } = string.Empty;

    /// <summary>Whether another's component names it, so the file must have it whatever it holds.</summary>
    public bool IsNamed { get; set; }
}

/// <summary>
/// The entities of a running world as the tree of a scene file, in the order of their IDs. One from a scene file keeps
/// the name it has there. Any other is called after its model, or else after one of its components.
/// </summary>
internal sealed class CaptureTree
{
    private readonly Dictionary<Entity, CapturedEntity> _byEntity = [];
    private readonly Dictionary<string, CapturedEntity> _byPath = new(StringComparer.Ordinal);
    private readonly Dictionary<Entity, string> _namesInFiles = [];
    private readonly Content _content;
    private readonly bool _isPart;

    /// <param name="only">The entity to take with what's under it, or null for all of the world.</param>
    /// <exception cref="ContentException">That entity is under itself, so it has no place in a tree.</exception>
    public CaptureTree(World world, Scene? open, Content content, Entity? only = null)
    {
        _content = content;
        _isPart = only is not null;
        Gather(world);
        foreach (var copy in SceneCopy.AllIn(world, open))
        {
            Name(copy);
        }

        var tops = new List<CapturedEntity>();
        foreach (var captured in All)
        {
            (Above(captured)?.Children ?? tops).Add(captured);
        }

        Tops = only is { } entity ? [Top(entity)] : tops;
        Place(Tops, string.Empty);
        if (_isPart)
        {
            All = [.. All.Where(captured => captured.Path.Length > 0)];
        }
    }

    public IReadOnlyList<CapturedEntity> Tops { get; }

    public IReadOnlyList<CapturedEntity> All { get; private set; } = [];

    /// <summary>The entity at a path, which must be one that <see cref="PathOf"/> gave.</summary>
    public Entity At(string path) => _byPath[path].Entity;

    /// <summary>The path of an entity that a component names, or null when it's gone.</summary>
    /// <exception cref="JsonException">It's not among the ones that are taken.</exception>
    public string? PathOf(Entity entity)
    {
        if (!_byEntity.TryGetValue(entity, out var named))
        {
            return null;
        }

        if (named.Path.Length == 0)
        {
            return _isPart ? throw new JsonException("names an entity that isn't captured with it") : null;
        }

        named.IsNamed = true;
        return named.Path;
    }

    private CapturedEntity? Above(CapturedEntity entity) =>
        entity.Components.OfType<Parent>().Select(parent => _byEntity.GetValueOrDefault(parent.Value)).FirstOrDefault();

    /// <summary>The entity that's taken alone, which the file has whatever it holds.</summary>
    private CapturedEntity Top(Entity only)
    {
        var top = _byEntity[only];
        var seen = new HashSet<CapturedEntity>();
        for (var above = Above(top); above is not null && seen.Add(above); above = Above(above))
        {
            if (above == top)
            {
                throw new ContentException([$"{LinkLines.Id(only)} is under itself, so it has no place in a scene."]);
            }
        }

        top.IsNamed = true;
        return top;
    }

    private void Gather(World world)
    {
        var all = new List<CapturedEntity>();
        int index = -1;
        while (world.Archetypes.NextMatching(ref index, default) is { } archetype)
        {
            var columns = new List<ComponentColumn>();
            for (int type = archetype.Mask.Next(-1); type >= 0; type = archetype.Mask.Next(type))
            {
                if (LinkValues.NameOf(archetype.ColumnOf(type).Boxed(0).GetType()) is not null)
                {
                    columns.Add(archetype.ColumnOf(type));
                }
            }

            for (int row = 0; row < archetype.Count; row++)
            {
                all.Add(new CapturedEntity(archetype.Entities[row], [.. columns.Select(column => column.Boxed(row))]));
            }
        }

        all.Sort((one, other) => one.Entity.Id.CompareTo(other.Entity.Id));
        all.ForEach(entity => _byEntity.Add(entity.Entity, entity));
        All = all;
    }

    /// <summary>Remembers what a scene file calls the entities it became, and the one that holds them.</summary>
    private void Name(SceneCopy copy)
    {
        for (int i = 0; i < copy.Made.Length; i++)
        {
            _namesInFiles[copy.Made[i]] = ScenePath.LastOf(copy.Plan.Entities[i].Path);
        }

        if (copy.Under is { } holder)
        {
            _namesInFiles[holder] = ScenePath.LastOf(copy.Name);
        }
    }

    /// <summary>Gives entities that are beside each other names of their own, and then those below them.</summary>
    private void Place(IReadOnlyList<CapturedEntity> beside, string under)
    {
        var taken = new HashSet<string>(StringComparer.Ordinal);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        // A name from a file goes to the entity that has it there, and not to one that would be called the same.
        foreach (var entity in beside.OrderBy(entity => !_namesInFiles.ContainsKey(entity.Entity)))
        {
            string wanted = _namesInFiles.GetValueOrDefault(entity.Entity) ?? NameFor(entity);
            string name = wanted;
            while (!taken.Add(name))
            {
                counts[wanted] = counts.GetValueOrDefault(wanted, 1) + 1;
                name = $"{wanted} {counts[wanted]}";
            }

            entity.Path = ScenePath.Join(under, name);
            _byPath.Add(entity.Path, entity);
            Place(entity.Children, entity.Path);
        }
    }

    private string NameFor(CapturedEntity entity)
    {
        if (entity.Components.OfType<Model>().Select(model => AssetNames.Of(model.Value, _content)).FirstOrDefault() is { } model)
        {
            return ScenePath.LastOf(model).Split('.')[0];
        }

        // The game's own say more of what it is than the engine's.
        return entity.Components
            .Where(component => component is not (Transform or Parent))
            .OrderBy(component => component.GetType().Assembly == typeof(World).Assembly)
            .Select(component => LinkValues.NameOf(component.GetType()))
            .FirstOrDefault() ?? "entity";
    }
}
