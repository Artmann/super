namespace Super;

/// <summary>
/// What a system may change, such as <c>new Effects().Sets&lt;Tower&gt;().Spawns&lt;Shot&gt;()</c>. Give it as an
/// <see cref="IChangeSystem.Effects"/>, and <see cref="Systems"/> throws when the system's changes hold anything else.
/// </summary>
public sealed class Effects
{
    private readonly List<(Kind Kind, Type Type, Func<World, int>? Id)> _allowed = [];
    private readonly ComponentMask[] _masks = new ComponentMask[(int)Kind.Goes];
    private World? _world;

    // In the order they're listed, as the words that go before the types' names.
    private enum Kind
    {
        Sets,
        Spawns,
        Adds,
        Removes,
        Destroys,
        Goes,
    }

    /// <summary>It may give entities new values for this component.</summary>
    public Effects Sets<T>()
        where T : struct => Allow(Kind.Sets, typeof(T), static world => world.TypeId<T>());

    /// <summary>It may spawn entities that have this component.</summary>
    public Effects Spawns<T>()
        where T : struct => Allow(Kind.Spawns, typeof(T), static world => world.TypeId<T>());

    /// <summary>It may give this component to entities that lack it.</summary>
    public Effects Adds<T>()
        where T : struct => Allow(Kind.Adds, typeof(T), static world => world.TypeId<T>());

    /// <summary>It may take this component away.</summary>
    public Effects Removes<T>()
        where T : struct => Allow(Kind.Removes, typeof(T), static world => world.TypeId<T>());

    /// <summary>It may destroy entities that have this component.</summary>
    public Effects Destroys<T>()
        where T : struct => Allow(Kind.Destroys, typeof(T), static world => world.TypeId<T>());

    /// <summary>It may go to states of this kind.</summary>
    public Effects Goes<TState>()
        where TState : struct, Enum => Allow(Kind.Goes, typeof(TState), null);

    /// <summary>The effects in words, such as "sets Tower, Aim; spawns Shot".</summary>
    public override string ToString()
    {
        var parts = new List<string>();
        foreach (var kind in Enum.GetValues<Kind>())
        {
            var names = _allowed.Where(allowed => allowed.Kind == kind).Select(allowed => allowed.Type.Name).ToList();
            if (names.Count > 0)
            {
                parts.Add($"{kind.ToString().ToLowerInvariant()}{(kind == Kind.Goes ? " to" : "")} {string.Join(", ", names)}");
            }
        }

        return parts.Count == 0 ? "nothing" : string.Join("; ", parts);
    }

    /// <summary>What the changes do that these effects leave out, in words, or null when they keep to them.</summary>
    internal string? Breaks(Changes changes)
    {
        Resolve(changes.World);
        for (int type = 0; type < changes.Held.Count; type++)
        {
            if (changes.Held[type] is { IsEmpty: false } values && !_masks[(int)Kind.Sets].Has(type))
            {
                return $"sets {values.Name}";
            }
        }

        foreach (var change in changes.Shape.Log)
        {
            if (Breaks(changes, change) is { } broken)
            {
                return broken;
            }
        }

        foreach (var going in changes.Going)
        {
            if (!_allowed.Contains((Kind.Goes, going.State, null)))
            {
                return $"goes to {going.State.Name}.{going}";
            }
        }

        return null;
    }

    private string? Breaks(Changes changes, ShapeChange change)
    {
        var world = changes.World;
        var types = world.Archetypes.Types;
        switch (change.Kind)
        {
            case ShapeKind.Spawn:
                var spawned = changes.Shape.Kept.PlanOf(change.Index).Target.Mask;
                return spawned.And(_masks[(int)Kind.Spawns]).IsEmpty ? $"spawns an entity with {Names(types, spawned)}" : null;
            case ShapeKind.Add:
                return _masks[(int)Kind.Adds].Has(change.Type) ? null : $"adds {types.NameOf(change.Type)}";
            case ShapeKind.Remove:
                return _masks[(int)Kind.Removes].Has(change.Type) ? null : $"removes {types.NameOf(change.Type)}";
            default:
                // One the changes spawn themselves has nothing yet, and is theirs to take back.
                var destroyed = world.Entities.Of(change.Entity).Archetype!.Mask;
                bool allowed = !destroyed.And(_masks[(int)Kind.Destroys]).IsEmpty || changes.Shape.Spawned.Contains(change.Entity);
                return allowed ? null : $"destroys entity {change.Entity.Id}, which has {Names(types, destroyed)}";
        }
    }

    private static string Names(ComponentTypes types, ComponentMask mask)
    {
        var names = new List<string>();
        for (int type = mask.Next(-1); type >= 0; type = mask.Next(type))
        {
            names.Add(types.NameOf(type));
        }

        return string.Join(", ", names);
    }

    private Effects Allow(Kind kind, Type type, Func<World, int>? id)
    {
        _allowed.Add((kind, type, id));
        _world = null;
        return this;
    }

    // Type IDs belong to a world, so the masks are worked out for the one the changes are to.
    private void Resolve(World world)
    {
        if (ReferenceEquals(_world, world))
        {
            return;
        }

        Array.Clear(_masks);
        foreach (var (kind, _, id) in _allowed)
        {
            if (id is not null)
            {
                _masks[(int)kind] = _masks[(int)kind].With(id(world));
            }
        }

        _world = world;
    }
}
