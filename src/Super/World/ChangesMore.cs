using System.Text;
using Microsoft.Extensions.DependencyInjection;

namespace Super;

/// <summary>Spawns as part of <see cref="Changes"/>.</summary>
public static class ChangesSpawn
{
    /// <summary>
    /// Makes an entity with these components, in <paramref name="scene"/> if there is one. Other changes here can use the
    /// entity at once, such as in a <see cref="Parent"/>, but it has no components until they're applied.
    /// </summary>
    public static Entity Spawn<T1>(this Changes changes, Scene? scene, in T1 first)
        where T1 : struct => changes.Spawned(changes.Shape.Spawning(scene).Fill(in first));

    /// <inheritdoc cref="Spawn{T1}"/>
    public static Entity Spawn<T1, T2>(this Changes changes, Scene? scene, in T1 first, in T2 second)
        where T1 : struct
        where T2 : struct => changes.Spawned(changes.Shape.Spawning(scene).Fill(in first, in second));

    /// <inheritdoc cref="Spawn{T1}"/>
    public static Entity Spawn<T1, T2, T3>(this Changes changes, Scene? scene, in T1 first, in T2 second, in T3 third)
        where T1 : struct
        where T2 : struct
        where T3 : struct => changes.Spawned(changes.Shape.Spawning(scene).Fill(in first, in second, in third));

    extension(Changes changes)
    {
        /// <inheritdoc cref="Spawn{T1}"/>
        public Entity Spawn<T1, T2, T3, T4>(Scene? scene, in T1 first, in T2 second, in T3 third, in T4 fourth)
            where T1 : struct
            where T2 : struct
            where T3 : struct
            where T4 : struct => changes.Spawned(changes.Shape.Spawning(scene).Fill(in first, in second, in third, in fourth));
    }

    private static Entity Spawned(this Changes changes, Entity entity)
    {
        changes.ThrowIfApplied();
        return changes.Shape.Spawn(entity);
    }
}

/// <summary>Changes to every entity that has a component, without a loop.</summary>
public static class ChangesEach
{
    /// <summary>Changes the component of every entity that has one by a rule, such as each tower's by the time that passed.</summary>
    public static void Each<T, TWith>(this Changes changes, TWith with, Rule<T, TWith> rule)
        where T : struct
    {
        foreach (var chunk in changes.World.ReadOnly.Chunks<T>())
        {
            foreach (ref var value in changes.Edit<T>(chunk))
            {
                value = rule(in value, with);
            }
        }
    }

    /// <summary>Gives every entity that has the component this value.</summary>
    public static void SetAll<T>(this Changes changes, T value)
        where T : struct
    {
        foreach (var chunk in changes.World.ReadOnly.Chunks<T>())
        {
            changes.Edit<T>(chunk).Fill(value);
        }
    }
}

/// <summary>What <see cref="Changes"/> hold, to ask about before they're applied, and going to a game state.</summary>
public static class ChangesFacts
{
    extension(Changes changes)
    {
        /// <summary>The entities these changes spawn, in order.</summary>
        public IReadOnlyList<Entity> Spawned => changes.Shape.Spawned;

        /// <summary>The entities these changes destroy.</summary>
        public IReadOnlyCollection<Entity> Destroyed => changes.Shape.Destroyed;
    }

    /// <summary>
    /// Goes to a game state when the changes are applied, as <see cref="States{TState}.Set"/> does. Only
    /// <see cref="Systems"/> can apply changes that do.
    /// </summary>
    public static void Go<TState>(this Changes changes, TState state)
        where TState : struct, Enum
    {
        changes.ThrowIfApplied();
        changes.Going.Add(new Going<TState>(state));
    }

    private sealed class Going<TState>(TState state) : Going
        where TState : struct, Enum
    {
        public override Type State => typeof(TState);

        public override void Apply(IServiceProvider services) => services.GetRequiredService<States<TState>>().Set(state);

        public override string ToString() => $"{state}";
    }
}

/// <summary>Changes as text.</summary>
internal static class ChangesText
{
    /// <summary>
    /// A line for each change. When <paramref name="exact"/>, it has every value, and names nothing that differs between
    /// two sets of the same changes, so the texts of two can be compared.
    /// </summary>
    public static string Of(Changes changes, bool exact)
    {
        var text = new StringBuilder();
        foreach (var values in changes.Held)
        {
            values?.Describe(text, exact);
        }

        changes.Shape.Describe(text, exact);
        foreach (var going in changes.Going)
        {
            text.AppendLine($"Go to {going}");
        }

        return text.ToString();
    }
}
