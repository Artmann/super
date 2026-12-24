namespace OutpostExample;

/// <summary>What the player has: gold to build with, lives to lose, and the enemies their towers have killed.</summary>
public record struct Player(int Gold, int Lives, int Killed)
{
    /// <summary>How a new game starts.</summary>
    public static readonly Player Start = new(Gold: 100, Lives: 10, Killed: 0);

    /// <summary>The player after killing one of these, which pays its reward.</summary>
    public static Player Kill(in Player player, EnemyKind kind) =>
        player with { Gold = player.Gold + Enemies.Stats(kind).Reward, Killed = player.Killed + 1 };

    public static Player Pay(in Player player, int gold) => player with { Gold = player.Gold - gold };

    public static Player LoseLife(in Player player, int lives) => player with { Lives = player.Lives - lives };
}
