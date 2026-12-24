using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;

namespace Super;

/// <summary>One part of a game's update, such as moving enemies or spawning waves, run by <see cref="Systems"/>.</summary>
public interface ISystem
{
    /// <summary>Runs once a tick, when the game calls <see cref="Systems.Update"/>.</summary>
    void Update(GameTime time);
}

/// <summary>
/// A system that can't change the world itself. It returns what should change, and <see cref="Systems"/> makes those
/// changes before the next system runs.
/// </summary>
public interface IChangeSystem : ISystem
{
    /// <summary>
    /// What the system may change. <see cref="Systems"/> throws when its changes hold anything else. Null, as it is
    /// unless the system says, leaves it unchecked.
    /// </summary>
    Effects? Effects => null;

    /// <summary>Decides what should change this tick, from the world as it is.</summary>
    Changes Update(ReadOnlyWorld world, GameTime time);

    void ISystem.Update(GameTime time) =>
        throw new InvalidOperationException($"{GetType().Name} returns its changes. Run it with Systems, or apply them yourself.");
}

/// <summary>
/// Runs a game's systems in the order they were added, if you'd rather split <c>Update</c> up than write it in one
/// place. Ask for it in your game's constructor, add each system once, and call <see cref="Update"/> from the game's
/// <c>Update</c>: nothing runs on its own, so the game still says when.
/// </summary>
public sealed class Systems(IServiceProvider services)
{
    private readonly List<ISystem> _systems = [];
    private readonly List<AlwaysRule> _always = [];
    private World? _world;

    /// <summary>
    /// Asks each <see cref="IChangeSystem"/> twice a tick, and throws when its answers differ: it then decides from
    /// something outside the world, such as a field of its own. It takes twice the time, so it's for tests.
    /// </summary>
    public bool Strict { get; set; }

    /// <summary>
    /// Makes a <typeparamref name="T"/> and adds it after the others. It gets what its constructor asks for from the
    /// game's services, such as <see cref="World"/> or <see cref="Input"/>, without being registered itself. When it is
    /// registered, that same one is added, so other classes can ask for it too. An <see cref="IChangeSystem"/> can't ask
    /// for the <see cref="World"/>.
    /// </summary>
    public Systems Add<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>()
        where T : class, ISystem
    {
        foreach (var system in _systems)
        {
            if (system is T)
            {
                throw new InvalidOperationException($"{typeof(T).Name} is added already.");
            }
        }

        bool takesWorld = typeof(T).GetConstructors().Any(made => made.GetParameters().Any(asked => asked.ParameterType == typeof(World)));
        if (takesWorld && typeof(IChangeSystem).IsAssignableFrom(typeof(T)))
        {
            throw new InvalidOperationException($"{typeof(T).Name} returns its changes, so it can't ask for the World. Its Update is given one to read.");
        }

        _systems.Add(ActivatorUtilities.GetServiceOrCreateInstance<T>(services));
        return this;
    }

    /// <summary>
    /// A rule every <typeparamref name="T"/> must keep, such as gold never going below zero. It's asked about each new
    /// value in an <see cref="IChangeSystem"/>'s changes, and a system that breaks it throws before anything changes.
    /// </summary>
    public Systems Always<T>(string rule, Func<T, bool> holds)
        where T : struct
    {
        _always.Add(new AlwaysRule<T>(rule, holds));
        return this;
    }

    /// <summary>Runs every system once, in the order they were added.</summary>
    public void Update(GameTime time)
    {
        foreach (var system in _systems)
        {
            if (system is IChangeSystem changing)
            {
                Apply(changing, time);
                continue;
            }

            system.Update(time);
        }
    }

    private void Apply(IChangeSystem system, GameTime time)
    {
        _world ??= services.GetRequiredService<World>();
        var changes = system.Update(_world.ReadOnly, time);
        string? broken = null;
        if (Strict)
        {
            string first = ChangesText.Of(changes, exact: true);
            changes.Close(services, apply: false);
            changes = system.Update(_world.ReadOnly, time);
            broken = Difference(first, ChangesText.Of(changes, exact: true));
        }

        if (system.Effects is { } effects && effects.Breaks(changes) is { } effect)
        {
            broken ??= $"{effect}, which its effects leave out. It may only do this: {effects}.";
        }

        foreach (var rule in _always)
        {
            broken ??= rule.Breaks(changes);
        }

        if (broken is not null)
        {
            changes.Close(services, apply: false);
            throw new InvalidOperationException($"{system.GetType().Name} {broken}");
        }

        changes.Close(services);
    }

    // Says where two answers part, or null when they're the same.
    private static string? Difference(string first, string second)
    {
        if (first == second)
        {
            return null;
        }

        string[] before = first.Split(Environment.NewLine);
        string[] after = second.Split(Environment.NewLine);
        int at = 0;
        while (at < before.Length && at < after.Length && before[at] == after[at])
        {
            at++;
        }

        return "gave different changes when asked twice about the same world, so it decides from something outside the world. "
            + $"First \"{before.ElementAtOrDefault(at)}\", then \"{after.ElementAtOrDefault(at)}\".";
    }
}

/// <summary>A rule from <see cref="Systems.Always{T}"/>.</summary>
internal abstract class AlwaysRule
{
    /// <summary>How the changes break the rule, in words, or null when they keep it.</summary>
    public abstract string? Breaks(Changes changes);
}

internal sealed class AlwaysRule<T>(string rule, Func<T, bool> holds) : AlwaysRule
    where T : struct
{
    private readonly Func<T, bool> _breaks = value => !holds(value);

    public override string? Breaks(Changes changes)
    {
        int type = changes.World.Archetypes.TypeIdOrMissing<T>();
        if (type < 0)
        {
            return null;
        }

        if (type < changes.Held.Count && changes.Held[type] is ChangedValues<T> values && values.TryFind(_breaks, out var entity, out var value))
        {
            return $"would make entity {entity.Id}'s {value}, which breaks the rule: {rule}.";
        }

        return changes.Shape.Kept.TryFind(type, _breaks, out value)
            ? $"would give an entity the {value}, which breaks the rule: {rule}."
            : null;
    }
}
