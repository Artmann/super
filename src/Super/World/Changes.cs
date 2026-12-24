using System.Runtime.CompilerServices;

namespace Super;

/// <summary>Works out a component's new value from its value now and something else, such as an enemy's from the damage it takes.</summary>
public delegate T Rule<T, in TWith>(in T value, TWith with);

/// <summary>
/// What should change in a world. Nothing in it has happened until <see cref="Apply"/>, so a system can decide everything
/// from the world as it was, and return it. Get one from <see cref="ReadOnlyWorld.Changes"/>, and apply it once. It's
/// then used again for the next, so don't keep it.
/// </summary>
public sealed class Changes
{
    private bool _open = true;

    internal Changes(World world)
    {
        World = world;
        Shape = new ChangedShape(world);
    }

    internal World World { get; }

    /// <summary>The new values, by component type ID. Null for a type with none yet.</summary>
    internal List<ChangedValues?> Held { get; } = [];

    internal ChangedShape Shape { get; }

    /// <summary>The game states these changes go to.</summary>
    internal List<Going> Going { get; } = [];

    /// <summary>
    /// Gives an entity a new value for a component it has. Throws when these changes already have one, since it would be
    /// lost. Use <see cref="Update"/> to build on it.
    /// </summary>
    public void Set<T>(Entity entity, in T value)
        where T : struct
    {
        var values = Values<T>();
        if (values.Has(entity))
        {
            throw new InvalidOperationException(
                $"Entity {entity.Id} already has a new {typeof(T).Name} here, which would be lost. Use Update to build on it.");
        }

        _ = World.Get<T>(entity); // Throws now, where the mistake is, when there's none to change.
        values.Put(entity, in value);
    }

    /// <summary>
    /// Changes a component by a rule, and gives the new value. It builds on what these changes hold already, so two hits
    /// on one enemy both count.
    /// </summary>
    public T Update<T, TWith>(Entity entity, TWith with, Rule<T, TWith> rule)
        where T : struct
    {
        var values = Values<T>();
        T value = values.Has(entity) ? rule(in values.Of(entity), with) : rule(in World.Get<T>(entity), with);
        values.Put(entity, in value);
        return value;
    }

    /// <summary>
    /// An entity's component as it will be once these changes are applied: its new value if they give it one, the value
    /// it's spawned with if they spawn it, and otherwise the world's.
    /// </summary>
    public T Get<T>(Entity entity)
        where T : struct
    {
        var values = Values<T>();
        if (values.Has(entity))
        {
            return values.Of(entity);
        }

        return Shape.TryRead(entity, out T given) ? given : World.Get<T>(entity);
    }

    /// <summary>
    /// A copy of a component's values for every entity in the chunk, to change. For when all of them change, where it's
    /// much faster than <see cref="Set"/>. <see cref="Update"/> can build on them afterwards.
    /// </summary>
    public Span<T> Edit<T>(ReadOnlyChunk chunk)
        where T : struct => Values<T>().Edit(chunk.Archetype);

    /// <summary>Gives an entity a component it doesn't have.</summary>
    public void Add<T>(Entity entity, in T component)
        where T : struct
    {
        ThrowIfApplied();
        Shape.Add(entity, in component);
    }

    /// <summary>Takes a component away. Does nothing if the entity doesn't have it by then.</summary>
    public void Remove<T>(Entity entity)
        where T : struct
    {
        ThrowIfApplied();
        Shape.Remove<T>(entity);
    }

    /// <summary>Removes an entity. More than once is the same as once.</summary>
    public void Destroy(Entity entity)
    {
        ThrowIfApplied();
        Shape.Destroy(entity);
    }

    /// <summary>Whether an entity is alive, and these changes don't destroy it.</summary>
    public bool IsAlive(Entity entity) => World.IsAlive(entity) && !Shape.Destroyed.Contains(entity);

    /// <summary>Makes every change: new values first, then what spawns, comes, goes and dies, in the order it was asked for.</summary>
    public void Apply() => Close(null);

    /// <summary>Every change, a line each, for a log or a debugger. Ask before they're applied.</summary>
    public override string ToString() => ChangesText.Of(this, exact: false);

    /// <summary>
    /// Applies the changes, or drops them. Going to a game state needs the game's <paramref name="services"/>, which
    /// <see cref="Systems"/> has.
    /// </summary>
    internal void Close(IServiceProvider? services, bool apply = true)
    {
        ThrowIfApplied();
        if (World.IsQuerying)
        {
            throw new InvalidOperationException("Changes can't be applied inside a query. Apply them after it.");
        }

        if (apply && Going.Count > 0 && services is null)
        {
            throw new InvalidOperationException("These changes go to another game state, which only Systems can do. Return them from a system it runs.");
        }

        _open = false;
        foreach (var values in Held)
        {
            if (apply)
            {
                values?.Apply();
            }
            else
            {
                values?.Forget();
            }
        }

        if (apply)
        {
            Shape.Apply();
            foreach (var going in Going)
            {
                going.Apply(services!);
            }
        }
        else
        {
            Shape.Forget();
        }

        Going.Clear();
    }

    /// <summary>Opens applied changes again, empty, for the next to use. False when they're still being filled.</summary>
    internal bool TryReopen() => !_open && (_open = true);

    internal void ThrowIfApplied()
    {
        if (!_open)
        {
            throw new InvalidOperationException("These changes were applied already. Ask the world for new ones.");
        }
    }

    private ChangedValues<T> Values<T>()
        where T : struct
    {
        ThrowIfApplied();
        int type = World.TypeId<T>();
        while (Held.Count <= type)
        {
            Held.Add(null);
        }

        return (ChangedValues<T>)(Held[type] ??= new ChangedValues<T>(World));
    }
}

/// <summary>One set of changes for each world, used again once applied, so changes allocate nothing once a game is under way.</summary>
internal static class KeptChanges
{
    private static readonly ConditionalWeakTable<World, Changes> Kept = [];

    public static Changes For(World world)
    {
        var changes = Kept.GetValue(world, static world =>
        {
            var made = new Changes(world);
            made.Close(null, apply: false);
            return made;
        });

        // Two sets filled at once are rare, such as a test's own beside a system's, and the second is made new.
        return changes.TryReopen() ? changes : new Changes(world);
    }
}

/// <summary>A game state that changes go to.</summary>
internal abstract class Going
{
    public abstract Type State { get; }

    public abstract void Apply(IServiceProvider services);
}
