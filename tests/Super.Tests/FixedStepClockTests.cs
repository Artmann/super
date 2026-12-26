namespace Super.Tests;

public class FixedStepClockTests
{
    [Fact]
    public void A_fast_display_gets_a_tick_only_when_one_is_due()
    {
        var clock = new FixedStepClock(30);
        int ticks = 0;
        for (int frame = 0; frame < 240; frame++)
        {
            ticks += clock.Advance(1.0 / 240);
        }

        Assert.InRange(ticks, 29, 30);
    }

    [Fact]
    public void A_slow_display_gets_several_ticks_in_one_frame()
    {
        var clock = new FixedStepClock(30);

        Assert.Equal(3, clock.Advance(0.1001));
    }

    [Fact]
    public void Held_it_shows_the_last_tick_and_then_goes_on_from_there()
    {
        var clock = new FixedStepClock(10);
        clock.Advance(0.13);

        clock.Hold();
        clock.Hold();
        Assert.Equal(1f, clock.Blend);

        Assert.Equal(1, clock.Advance(0.02));
        Assert.Equal(0.2f, clock.Blend, 0.001f);
    }

    [Fact]
    public void Leftover_time_is_kept_and_shows_up_as_blend()
    {
        var clock = new FixedStepClock(10);

        Assert.Equal(0, clock.Advance(0.05));
        Assert.Equal(0.5f, clock.Blend, 0.001f);

        Assert.Equal(1, clock.Advance(0.05001));
        Assert.Equal(0f, clock.Blend, 0.001f);
    }

    [Fact]
    public void A_long_stall_doesnt_become_a_flood_of_ticks()
    {
        var clock = new FixedStepClock(30);

        // A stall loses all but a quarter of a second, and a quarter of a second at 30 a second is 7.5 ticks.
        Assert.Equal(7, clock.Advance(60.0));
    }

    [Fact]
    public void After_resume_a_minute_away_plays_one_tick()
    {
        var clock = new FixedStepClock(60);

        clock.Resume();

        Assert.Equal(1, clock.Advance(60.0));
        Assert.Equal(1, clock.Advance(1.0 / 60));
    }

    [Fact]
    public void Resume_drops_time_already_waiting()
    {
        var clock = new FixedStepClock(60);
        Assert.Equal(0, clock.Advance(0.5 / 60));

        clock.Resume();

        Assert.Equal(0, clock.Advance(0.75 / 60));
        Assert.Equal(0.75f, clock.Blend, 0.0001f);
    }

    [Fact]
    public void GameTime_rejects_a_tick_rate_of_zero()
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => new GameTime(0));
        Assert.Equal("ticksPerSecond", error.ParamName);
        Assert.StartsWith("There must be at least one tick per second.", error.Message);
    }
}
