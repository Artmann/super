using System.Numerics;
using Super;
using Super.Testing;

namespace Fox.Tests;

/// <summary>
/// Pins how the fox plays, so engine work that isn't meant to change a game can't. The numbers were recorded on
/// main before the layers work began; change them only in a change that means to move the fox.
/// </summary>
public sealed class ReplayTests
{
    [Fact]
    [Trait("Speed", "Slow")]
    public void The_run_script_ends_where_it_did_before_layers()
    {
        using var run = HeadlessGame.Create<FoxGame>(7);
        run.Play(run.Game.Scripts["run"]);

        run.Ticks(600);

        Vector3? fox = null;
        foreach (var row in run.World.Query<Animated, Transform>())
        {
            if (ReferenceEquals(row.First.Value, run.Game.Animator))
            {
                fox = row.Second.Position;
            }
        }

        Assert.NotNull(fox);
        Assert.Equal(2.4f, run.Game.Speed, 5);
        Assert.Equal(70, run.Game.Steps);
        Assert.Equal(3.10705f, fox.Value.X, 5);
        Assert.Equal(0f, fox.Value.Y, 5);
        Assert.Equal(-2.51918f, fox.Value.Z, 5);
    }
}
