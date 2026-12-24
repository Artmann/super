using System.Runtime.CompilerServices;

namespace Super;

/// <summary>
/// Counts the entities that have a component, finds the one entity that has it, such as the player or the camera, and
/// reads a component that may be gone. None allocates or starts a query, so they are safe anywhere, each tick.
/// </summary>
public static class WorldFind
{
    /// <summary>How many entities have a <typeparamref name="T"/>.</summary>
    public static int Count<T>(this World world)
        where T : struct
    {
        int count = 0;
        int type = world.Archetypes.TypeIdOrMissing<T>();
        if (type < 0)
        {
            return count;
        }

        var mask = default(ComponentMask).With(type);
        int index = -1;
        while (world.Archetypes.NextMatching(ref index, mask) is { } archetype)
        {
            count += archetype.Count;
        }

        return count;
    }

    /// <summary>
    /// The one entity that has a <typeparamref name="T"/>. Throws when there is none or more than one, so use it for
    /// things a game has exactly one of. Read its component with <c>world.Get</c>.
    /// </summary>
    public static Entity Single<T>(this World world)
        where T : struct
    {
        if (world.TrySingle<T>(out var entity))
        {
            return entity;
        }

        int count = world.Count<T>();
        throw new InvalidOperationException(
            count == 0
                ? $"No entity has a {typeof(T).Name}."
                : $"{count} entities have a {typeof(T).Name}, where exactly one was expected.");
    }

    /// <summary>
    /// The one <typeparamref name="T"/> in the world, to read or change in place, as in
    /// <c>world.Only&lt;Score&gt;().Points += 10</c>. Throws when there is none or more than one. Put a level's
    /// own state on an entity its scene spawns and it starts afresh whenever the scene is built.
    /// </summary>
    public static ref T Only<T>(this World world)
        where T : struct => ref world.Get<T>(world.Single<T>());

    /// <summary>
    /// Finds the one entity that has a <typeparamref name="T"/>. False when there is none, and when there is more
    /// than one, since no one of them is the answer.
    /// </summary>
    public static bool TrySingle<T>(this World world, out Entity entity)
        where T : struct
    {
        entity = default;
        int type = world.Archetypes.TypeIdOrMissing<T>();
        if (type < 0)
        {
            return false;
        }

        var mask = default(ComponentMask).With(type);
        int index = -1;
        if (world.Archetypes.NextMatching(ref index, mask) is not { Count: 1 } archetype
            || world.Archetypes.NextMatching(ref index, mask) is not null)
        {
            return false;
        }

        entity = archetype.Entities[0];
        return true;
    }

    /// <summary>
    /// The entity's component by reference, like <see cref="World.Get{T}"/>, for one that may be gone:
    /// <paramref name="found"/> is false when the entity is dead or has no <typeparamref name="T"/>. Check it first,
    /// since the reference then points at nothing and using it throws <see cref="NullReferenceException"/>.
    /// </summary>
    public static ref T TryGet<T>(this World world, Entity entity, out bool found)
        where T : struct
    {
        int type = world.Archetypes.TypeIdOrMissing<T>();
        found = type >= 0 && world.IsAlive(entity) && world.Has(entity, type);
        if (!found)
        {
            return ref Unsafe.NullRef<T>();
        }

        return ref world.Get<T>(entity);
    }
}
