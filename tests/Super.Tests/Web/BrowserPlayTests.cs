namespace Super.Tests.Web;

public class BrowserPlayTests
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

    private const double TickMilliseconds = 1000.0 / 60;

    [Fact]
    public void The_first_frame_plays_no_ticks()
    {
        using var host = new GameHost<Idle>(1, 60, null);
        var play = new BrowserPlay(host);

        Assert.Equal(0, Played(host, () => play.Frame(123456.0)));
        Assert.Equal(1, play.Frames);
    }

    [Fact]
    public void Frames_a_tick_apart_play_one_tick_each()
    {
        using var host = new GameHost<Idle>(1, 60, null);
        var play = new BrowserPlay(host);

        Assert.Equal(0, Played(host, () => play.Frame(1000.0)));
        Assert.Equal(1, Played(host, () => play.Frame(1000.0 + TickMilliseconds * 1.0001)));
        Assert.Equal(1, Played(host, () => play.Frame(1000.0 + TickMilliseconds * 2.0002)));
    }

    [Fact]
    public void A_tab_back_after_a_minute_plays_one_tick()
    {
        using var host = new GameHost<Idle>(1, 60, null);
        var play = new BrowserPlay(host);
        play.Frame(1000.0);

        play.Hidden();
        play.Shown();

        Assert.Equal(1, Played(host, () => play.Frame(61000.0)));
    }

    [Fact]
    public void A_hidden_tab_plays_nothing()
    {
        using var host = new GameHost<Idle>(1, 60, null);
        var play = new BrowserPlay(host);
        play.Frame(1000.0);

        play.Hidden();

        Assert.Equal(0, Played(host, () => play.Frame(2000.0)));
        Assert.Equal(1, play.Frames);
    }

    [Fact]
    public void Resizing_sets_the_screen_the_interface_lays_out_in()
    {
        using var host = new GameHost<Idle>(1, 60, null);
        var play = new BrowserPlay(host);

        play.Resized(800, 600);

        Assert.Equal(800, host.ScreenWidth);
        Assert.Equal(600, host.ScreenHeight);
    }

    private static long Played(GameLoop host, Action frame)
    {
        long before = host.Time.Tick;
        frame();
        return host.Time.Tick - before;
    }
}
