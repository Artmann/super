namespace Super.Tests;

public class GameLoopStepTests
{
    private sealed class Idle : IGame
    {
        public void Update(GameTime time)
        {
        }

        public void Draw(View view)
        {
        }
    }

    [Fact]
    public void Step_runs_the_ticks_the_time_covers()
    {
        using var host = new GameHost<Idle>(1, 60, null);
        var clock = new FixedStepClock(60);
        long before = host.Time.Tick;

        int ran = host.Step(clock, 0.05);

        Assert.Equal(3, ran);
        Assert.Equal(before + 3, host.Time.Tick);
    }
}
