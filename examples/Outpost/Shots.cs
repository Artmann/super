using System.Numerics;
using Super;

namespace OutpostExample;

/// <summary>Every shot in the air. A shot flies at its target and hits it when it gets there.</summary>
public sealed class Shots(Scenes scenes, Look look) : IChangeSystem
{
    public const float Speed = 14f;
    public const int Damage = 1;

    private static readonly Vector3 Glow = new(1f, 0.88f, 0.5f);

    public Effects Effects { get; } =
        new Effects().Sets<Transform>().Sets<Enemy>().Sets<Player>().Destroys<Shot>().Destroys<Enemy>();

    /// <summary>Puts a small yellow ball in the air at <paramref name="from"/>, flying at the target.</summary>
    public void Fire(Changes changes, Vector3 from, Entity target) =>
        changes.Spawn(scenes.Current, Transform.At(from, 0.4f), new Model(look.Sphere, Glow), new Shot(target));

    /// <summary>Flies every shot, and hits what it reaches. One whose target has died or reached the base is gone.</summary>
    public Changes Update(ReadOnlyWorld world, GameTime time)
    {
        var changes = world.Changes();
        foreach (var row in world.Query<Shot, Transform>())
        {
            var target = row.First.Target;
            if (!world.IsAlive(target))
            {
                changes.Destroy(row.Entity);
                continue;
            }

            // An enemy's transform is the middle of its body, which is where a shot aims.
            if (Fly(row.Second, world.Get<Transform>(target).Position, Speed * time.DeltaSeconds) is { } flown)
            {
                changes.Set(row.Entity, flown);
                continue;
            }

            changes.Destroy(row.Entity);
            Enemies.Hit(world, changes, target, Damage);
        }

        return changes;
    }

    /// <summary>The shot one step nearer to the spot it aims at, or null when it gets there.</summary>
    public static Transform? Fly(in Transform shot, Vector3 aim, float step)
    {
        var toTarget = aim - shot.Position;
        float distance = toTarget.Length();
        return distance <= step ? null : shot with { Position = shot.Position + toTarget / distance * step };
    }
}
