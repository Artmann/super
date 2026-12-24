using Super;

namespace OutpostExample;

/// <summary>An enemy on the road: what kind, how much health it has left, and how far it has walked.</summary>
/// <param name="Offset">How far to the side of the road's middle it walks, so a line of enemies doesn't look like a train.</param>
public record struct Enemy(EnemyKind Kind, int Health, float Distance, float Offset)
{
    /// <summary>The enemy after walking for this long.</summary>
    public readonly Enemy Walk(float seconds) => this with { Distance = Distance + Enemies.Stats(Kind).Speed * seconds };

    public static Enemy Hurt(in Enemy enemy, int damage) => enemy with { Health = enemy.Health - damage };
}

/// <summary>A tower on a tile, and the seconds until it can shoot again.</summary>
public record struct Tower(int X, int Z, float Reload)
{
    /// <summary>The tower this much later, nearer to its next shot.</summary>
    public static Tower Cool(in Tower tower, float seconds) => tower with { Reload = MathF.Max(0f, tower.Reload - seconds) };

    /// <summary>The tower after a shot, which it reloads for this long.</summary>
    public static Tower Fired(in Tower tower, float reload) => tower with { Reload = reload };
}

/// <summary>The enemy a tower would shoot now, and how far along the road it is. No enemy when none is in range.</summary>
public record struct Aim(Entity? Enemy, float Distance)
{
    /// <summary>Keeps the enemy that's nearest the base.</summary>
    public static Aim Better(in Aim best, Aim offer) => best.Enemy is null || offer.Distance > best.Distance ? offer : best;
}

/// <summary>Where the random numbers that place enemies have got to. In the world, so the same world always spawns the same enemy.</summary>
public record struct Dice(RandomState State)
{
    public static Dice Rolled(in Dice dice, RandomState state) => new(state);
}

/// <summary>A shot in the air, chasing the enemy it was fired at.</summary>
public record struct Shot(Entity Target);

/// <summary>How far the attack has got: which wave, how many of it are on the road, and the seconds until the next.</summary>
public record struct Wave(int Number, int Sent, float Wait)
{
    /// <summary>True once the last enemy of the last wave is on the road.</summary>
    public readonly bool AllSent => Number == Waves.Count && Sent == Waves.Size(Number);
}
