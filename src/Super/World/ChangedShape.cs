using System.Text;

namespace Super;

/// <summary>What <see cref="Changes"/> spawns, adds, removes and destroys, in the order it was asked for.</summary>
internal sealed class ChangedShape(World world)
{
    private readonly HashSet<Entity> _destroyed = [];
    private readonly List<Entity> _spawned = [];

    // What waits, for descriptions and checks. Index is where a spawn's or an add's values are kept.
    private readonly List<ShapeChange> _log = [];
    private PendingChanges _waiting = new();

    public IReadOnlyList<Entity> Spawned => _spawned;

    public IReadOnlyCollection<Entity> Destroyed => _destroyed;

    public IReadOnlyList<ShapeChange> Log => _log;

    public PendingValues Kept => _waiting.Values;

    public WorldSpawn.Spawning Spawning(Scene? scene) => new(world, scene?.Id ?? WorldSpawn.NoScene, _waiting);

    public Entity Spawn(Entity entity)
    {
        _log.Add(new ShapeChange(ShapeKind.Spawn, entity, -1, _spawned.Count));
        _spawned.Add(entity);
        return entity;
    }

    public void Add<T>(Entity entity, in T component)
        where T : struct
    {
        int type = world.TypeId<T>();
        _log.Add(new ShapeChange(ShapeKind.Add, entity, type, _waiting.Add(entity, type, in component)));
    }

    public void Remove<T>(Entity entity)
        where T : struct
    {
        _waiting.Remove(entity, world.TypeId<T>());
        _log.Add(new ShapeChange(ShapeKind.Remove, entity, world.TypeId<T>(), -1));
    }

    public void Destroy(Entity entity)
    {
        _ = world.Entities.Of(entity); // Throws now for a dead entity, where the mistake is.
        if (_destroyed.Add(entity))
        {
            _waiting.Destroy(entity);
            _log.Add(new ShapeChange(ShapeKind.Destroy, entity, -1, -1));
        }
    }

    /// <summary>The value a spawn here gave the entity, if these changes spawn it and gave it one.</summary>
    public bool TryRead<T>(Entity entity, out T value)
        where T : struct
    {
        int spawn = _spawned.Count == 0 ? -1 : _spawned.IndexOf(entity);
        value = default;
        return spawn >= 0 && Kept.TryRead(spawn, world.TypeId<T>(), out value);
    }

    public void Apply()
    {
        Clear();

        // OnAdded handlers wait for all of it, as they do for a query's changes.
        using var held = world.Pending.Hold(world);
        _waiting.Begin();
        _waiting.End(world);
    }

    /// <summary>Drops every change, and the entities that were made to be spawned.</summary>
    public void Forget()
    {
        foreach (var entity in _spawned)
        {
            world.Destroy(entity);
        }

        Clear();
        _waiting = new PendingChanges();
    }

    /// <summary>
    /// A line for each change. When <paramref name="exact"/>, spawns and adds give their values, and an entity spawned
    /// here goes by its place among them, so two sets of the same changes read the same.
    /// </summary>
    public void Describe(StringBuilder text, bool exact)
    {
        foreach (var change in _log)
        {
            int spawn = exact ? _spawned.IndexOf(change.Entity) : -1;
            text.Append(spawn >= 0 ? $"New entity {spawn}: " : $"Entity {change.Entity.Id}: ");
            text.Append(change.Kind.ToString().ToLowerInvariant());
            if (exact)
            {
                DescribeValues(change, text);
            }
            else if (change.Type >= 0)
            {
                text.Append(' ').Append(world.Archetypes.Types.NameOf(change.Type));
            }

            text.AppendLine();
        }

        for (int i = 0; exact && i < _spawned.Count; i++)
        {
            text.Replace(_spawned[i].ToString(), $"new entity {i}");
        }
    }

    private void DescribeValues(ShapeChange change, StringBuilder text)
    {
        if (change.Kind == ShapeKind.Spawn)
        {
            Kept.Describe(change.Index, text);
        }
        else if (change.Type >= 0)
        {
            text.Append(' ').Append(change.Index >= 0 ? Kept.Text(change.Type, change.Index) : world.Archetypes.Types.NameOf(change.Type));
        }
    }

    private void Clear()
    {
        _destroyed.Clear();
        _spawned.Clear();
        _log.Clear();
    }
}

internal enum ShapeKind
{
    Spawn,
    Add,
    Remove,
    Destroy,
}

/// <summary>One change to the world's shape. Type is the component's for an add or a remove, and -1 otherwise.</summary>
internal readonly record struct ShapeChange(ShapeKind Kind, Entity Entity, int Type, int Index);
