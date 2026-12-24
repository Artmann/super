using Super;

namespace OutpostExample;

/// <summary>Ends the game: lost when the lives run out, won when every wave is out and no enemy is left.</summary>
public sealed class Outcome : IChangeSystem
{
    public Effects Effects { get; } = new Effects().Goes<Screen>();

    public Changes Update(ReadOnlyWorld world, GameTime time)
    {
        var changes = world.Changes();
        if (world.Only<Player>().Lives <= 0)
        {
            changes.Go(Screen.Lost);
        }
        else if (world.Only<Wave>().AllSent && world.Count<Enemy>() == 0)
        {
            changes.Go(Screen.Won);
        }

        return changes;
    }
}
