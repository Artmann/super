namespace Super;

/// <summary>
/// Play in a browser tab, a frame at a time: the page calls <see cref="Frame"/> from each animation frame, and the game
/// runs the ticks the time since the last one covers, then draws. There is no loop here; the browser owns the frames.
/// </summary>
internal sealed class BrowserPlay
{
    private readonly GameLoop _host;
    private readonly FixedStepClock _clock;
    private double _last = double.NaN;
    private bool _hidden;

    public BrowserPlay(GameLoop host)
    {
        _host = host;
        _clock = new FixedStepClock(host.Time.TicksPerSecond);

        // A player can see a loading screen here, so loading may take real time, as in a window.
        host.Content.Store.Loading.Streaming = true;
    }

    /// <summary>How many frames have been played.</summary>
    public long Frames { get; private set; }

    /// <summary>
    /// Plays one frame at the page's time, in milliseconds, as <c>requestAnimationFrame</c> gives it. The first frame has
    /// nothing to measure from, so it plays no ticks.
    /// </summary>
    public void Frame(double milliseconds)
    {
        if (_hidden)
        {
            return;
        }

        double elapsed = double.IsNaN(_last) ? 0 : Math.Max(0, (milliseconds - _last) / 1000);
        _last = milliseconds;
        _host.Step(_clock, elapsed);
        _host.Draw(_clock.Blend);
        Frames++;
    }

    /// <summary>The tab went to the background. Browsers stop its frames; a page on a timer still calls, and gets nothing.</summary>
    public void Hidden() => _hidden = true;

    /// <summary>The tab is back. Its next frame plays one tick at most, not the time it was away.</summary>
    public void Shown()
    {
        _hidden = false;
        _clock.Resume();
    }

    /// <summary>The canvas changed size, in its own pixels, which is what the interface lays out in.</summary>
    public void Resized(int width, int height)
    {
        _host.ScreenWidth = width;
        _host.ScreenHeight = height;
    }
}
