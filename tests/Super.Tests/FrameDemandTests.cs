namespace Super.Tests;

/// <summary>How many frames a reason to draw is good for, in a window that draws on demand.</summary>
public class FrameDemandTests
{
    /// <summary>Draws a frame a tick from <paramref name="tick"/> on, for as long as one is due, and says how many that was.</summary>
    private static int Drain(FrameDemand demand, long tick, int settleTicks = 0, int turns = 0)
    {
        int drawn = 0;
        while (demand.IsDue && drawn < 1000)
        {
            demand.Drew(tick + drawn, settleTicks, turns);
            drawn++;
        }

        return drawn;
    }

    [Fact]
    public void A_window_that_just_opened_draws_until_its_picture_has_settled()
    {
        // The frames at ticks 0 and 1 may still be blending, and 48 after them let anti-aliasing build up.
        Assert.Equal(2 + 48, Drain(new FrameDemand(), tick: 0));
    }

    [Fact]
    public void A_reason_brings_frames_until_the_blend_and_the_anti_aliasing_are_done()
    {
        var demand = new FrameDemand();
        Drain(demand, tick: 0);
        Assert.False(demand.IsDue);

        demand.Wake(tick: 100);

        Assert.True(demand.IsDue);
        Assert.Equal(2 + 48, Drain(demand, tick: 100));
    }

    [Fact]
    public void Frames_drawn_before_the_ticks_have_moved_on_do_not_use_up_the_tail()
    {
        var demand = new FrameDemand();
        Drain(demand, tick: 0);
        demand.Wake(tick: 100);

        // A fast screen draws many frames in a tick, all of them before what the tick changed shows whole.
        for (int i = 0; i < 500; i++)
        {
            demand.Drew(tick: 101, settleTicks: 0, turns: 0);
        }

        Assert.Equal(48, Drain(demand, tick: 102));
    }

    [Fact]
    public void A_reason_that_comes_again_starts_the_tail_over()
    {
        var demand = new FrameDemand();
        Drain(demand, tick: 0);
        demand.Wake(tick: 100);
        for (int i = 0; i < 40; i++)
        {
            demand.Drew(tick: 100 + i, settleTicks: 0, turns: 0);
        }

        demand.Wake(tick: 140);

        Assert.Equal(2 + 48, Drain(demand, tick: 140));
    }

    [Fact]
    public void A_picture_that_moves_on_by_the_clock_is_drawn_for_that_long_and_then_settles()
    {
        var demand = new FrameDemand();
        Drain(demand, tick: 0);

        demand.Wake(tick: 100);

        Assert.Equal(240 + 48, Drain(demand, tick: 100, settleTicks: 240));
    }

    [Fact]
    public void Parts_drawn_one_a_frame_all_come_round_before_the_picture_settles()
    {
        var demand = new FrameDemand();
        Drain(demand, tick: 0);

        demand.Wake(tick: 100);

        // Seven frames for the round, on top of the blend's two and the 48 that settle.
        Assert.Equal(2 + 7 + 48, Drain(demand, tick: 100, turns: 7));
    }

    [Fact]
    public void A_change_to_the_interface_alone_brings_two_frames()
    {
        var demand = new FrameDemand();
        Drain(demand, tick: 0);

        demand.WakeForInterface();

        Assert.Equal(2, Drain(demand, tick: 100));
    }

    [Fact]
    public void A_change_to_the_interface_does_not_cut_a_settling_picture_short()
    {
        var demand = new FrameDemand();
        Drain(demand, tick: 0);
        demand.Wake(tick: 100);

        demand.WakeForInterface();

        Assert.Equal(2 + 48, Drain(demand, tick: 100));
    }
}
