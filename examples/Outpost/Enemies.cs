using System.Numerics;
using Super;

namespace OutpostExample;

public enum EnemyKind
{
    Walker,
    Runner,
    Brute,
}

/// <summary>How tough, fast and valuable a kind of enemy is, and how it looks.</summary>
public readonly record struct EnemyStats(int Health, float Speed, int Reward, float Size, Vector3 Color);

/// <summary>Every enemy on the road: spawning them, walking them to the base, and hitting them.</summary>
public sealed class Enemies(Scenes scenes, Field field, Look look, GameRandom random) : IChangeSystem
{
    // Set to where the world's dice have got to before each roll, so it keeps nothing of its own.
    private readonly RandomStream _offsets = random.Stream("enemies");

    public Effects Effects { get; } = new Effects().Sets<Enemy>().Sets<Transform>().Sets<Player>().Destroys<Enemy>();

    public static EnemyStats Stats(EnemyKind kind) => kind switch
    {
        EnemyKind.Walker => new(Health: 3, Speed: 2f, Reward: 10, Size: 0.4f, Color: new Vector3(0.88f, 0.38f, 0.32f)),
        EnemyKind.Runner => new(Health: 2, Speed: 4f, Reward: 6, Size: 0.3f, Color: new Vector3(0.92f, 0.78f, 0.42f)),
        EnemyKind.Brute => new(Health: 10, Speed: 1.2f, Reward: 25, Size: 0.65f, Color: new Vector3(0.58f, 0.46f, 0.7f)),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "There's no such enemy."),
    };

    /// <summary>Puts a new enemy at the start of the road, as part of this game, so a new game takes it away.</summary>
    public Entity Spawn(ReadOnlyWorld world, Changes changes, EnemyKind kind)
    {
        var dice = world.Single<Dice>();
        _offsets.State = changes.Get<Dice>(dice).State;
        var stats = Stats(kind);
        var enemy = new Enemy(kind, stats.Health, Distance: 0f, Offset: _offsets.Between(-0.3f, 0.3f));
        changes.Update<Dice, RandomState>(dice, _offsets.State, Dice.Rolled);

        // The capsule is 2 metres tall and its size scales it, so it's drawn as a capsule standing on the road.
        return changes.Spawn(
            scenes.Current,
            Transform.At(PositionAt(enemy, field.Road), stats.Size),
            new Model(look.Capsule, stats.Color),
            enemy);
    }

    /// <summary>Walks every enemy along the road. One that reaches the base costs a life and is gone.</summary>
    public Changes Update(ReadOnlyWorld world, GameTime time)
    {
        var changes = world.Changes();
        foreach (var row in world.Query<Enemy, Transform>())
        {
            var enemy = row.First.Walk(time.DeltaSeconds);
            if (enemy.Distance >= field.Road.Length)
            {
                changes.Destroy(row.Entity);
                changes.Update<Player, int>(world.Single<Player>(), 1, Player.LoseLife);
                continue;
            }

            changes.Set(row.Entity, enemy);
            changes.Set(row.Entity, row.Second with { Position = PositionAt(enemy, field.Road) });
        }

        return changes;
    }

    /// <summary>Takes health off an enemy. At zero it dies, and the player gets its reward. One dying already can't be hit.</summary>
    public static void Hit(ReadOnlyWorld world, Changes changes, Entity target, int damage)
    {
        if (!changes.IsAlive(target))
        {
            return;
        }

        var enemy = changes.Update<Enemy, int>(target, damage, Enemy.Hurt);
        if (enemy.Health <= 0)
        {
            changes.Destroy(target);
            changes.Update<Player, EnemyKind>(world.Single<Player>(), enemy.Kind, Player.Kill);
        }
    }

    /// <summary>Where each enemy that has been hit shows its health bar, just over its head, and the share of its health it has left.</summary>
    public static List<(Entity Enemy, Vector3 Head, float Left)> Wounded(ReadOnlyWorld world)
    {
        var wounded = new List<(Entity, Vector3, float)>();
        foreach (var row in world.Query<Enemy, Transform>())
        {
            var stats = Stats(row.First.Kind);
            if (row.First.Health < stats.Health)
            {
                wounded.Add((row.Entity, row.Second.Position + new Vector3(0f, stats.Size + 0.25f, 0f), row.First.Health / (float)stats.Health));
            }
        }

        return wounded;
    }

    /// <summary>The middle of the enemy's body: its spot on the road, lifted by its size.</summary>
    private static Vector3 PositionAt(in Enemy enemy, Spline road)
    {
        var pose = road.FrameAtDistance(enemy.Distance);
        return pose.Position + pose.Right * enemy.Offset + new Vector3(0, Stats(enemy.Kind).Size, 0);
    }
}
