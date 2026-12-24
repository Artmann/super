using System.Numerics;
using Super;

namespace OutpostExample;

/// <summary>The towers' shooting.</summary>
public sealed class Towers(Shots shots) : IChangeSystem
{
    public const float Range = 5f;
    public const float ReloadSeconds = 0.75f;

    /// <summary>How high above its tile a tower's shots start, at the top of its wall.</summary>
    private static readonly Vector3 Muzzle = new(0, 1.2f, 0);

    // Kept as the interface, so asking for pairs allocates nothing.
    private static readonly IRelation<Transform, Transform> InRange = new Within(Range);

    public Effects Effects { get; } = new Effects().Sets<Tower>().Sets<Aim>().Spawns<Shot>();

    /// <summary>Each tower that has reloaded shoots at the enemy in range that's nearest the base.</summary>
    public Changes Update(ReadOnlyWorld world, GameTime time)
    {
        var changes = world.Changes();
        changes.Each<Tower, float>(time.DeltaSeconds, Tower.Cool);
        changes.SetAll(new Aim());

        // Every enemy in range is an offer, and each tower keeps the best.
        foreach (var pair in world.Pairs(InRange).Between<Tower, Enemy>())
        {
            changes.Update<Aim, Aim>(pair.A, new Aim(pair.B, world.Get<Enemy>(pair.B).Distance), Aim.Better);
        }

        foreach (var row in world.Query<Tower, Transform>())
        {
            if (changes.Get<Tower>(row.Entity).Reload <= 0f && changes.Get<Aim>(row.Entity).Enemy is { } enemy)
            {
                shots.Fire(changes, row.Second.Position + Muzzle, enemy);
                changes.Update<Tower, float>(row.Entity, ReloadSeconds, Tower.Fired);
            }
        }

        return changes;
    }
}

/// <summary>Two things no further apart than a reach.</summary>
public readonly record struct Within(float Reach) : IRelation<Transform, Transform>
{
    public bool Holds(in Transform first, in Transform second) => Vector3.Distance(first.Position, second.Position) <= Reach;
}
