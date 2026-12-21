namespace Super;

/// <summary>
/// Play in a browser tab, a frame at a time: the page calls <see cref="Frame"/> from each animation frame, and the game
/// runs the ticks the time since the last one covers, then draws, and renders into the page's canvas when it has a
/// renderer. There is no loop here; the browser owns the frames.
/// </summary>
internal sealed class BrowserPlay
{
    private readonly GameLoop _host;
    private readonly FixedStepClock _clock;
    private readonly WindowFrames? _frames;
    private readonly SceneRenderer? _scene;
    private double _last = double.NaN;
    private double _played;
    private bool _hidden;

    /// <summary>Plays <paramref name="host"/>, rendering with <paramref name="scene"/>, or only drawing without one.</summary>
    public BrowserPlay(GameLoop host, SceneRenderer? scene = null)
    {
        _host = host;
        _clock = new FixedStepClock(host.Time.TicksPerSecond);
        _scene = scene;

        // The canvas's size is the one the page last gave, which the interface lays out in.
        _frames = scene is null ? null : new WindowFrames(() => (host.ScreenWidth, host.ScreenHeight), scene, hidden: false);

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
        _played += elapsed;
        _host.Content.Store.Loading.UploadBudget = TimeSpan.FromMilliseconds(_host.Graphics.Screen.UploadBudget);
        _host.Step(_clock, elapsed);
        if (_frames is null)
        {
            _host.Draw(_clock.Blend);
        }
        else
        {
            _frames.Draw(_host, _clock.Blend);
            _frames.Show(_host, (float)_played);
        }

        // After Draw, which hands over the sounds this frame started.
        _host.Audio.Device.Pump((float)elapsed);
        Frames++;
    }

    /// <summary>
    /// Plays <paramref name="ticks"/> ticks at once and renders until the picture settles, as <c>--screenshot</c> does on
    /// the desktop, so the canvas holds the same shot. Content loads whole before each frame is rendered, as it does for
    /// a desktop shot: what has to be fetched is waited for first, so no frame is drawn without it. Auto exposure
    /// adapts over the frames played, and the settling frames don't move it, so a frame without the scene in it would
    /// leave the shot too dark or too bright. Content that can't arrive fails the shot with what went wrong.
    /// </summary>
    public async Task Shot(long ticks)
    {
        if (_frames is null)
        {
            throw new InvalidOperationException("A shot needs a renderer, and this play has none.");
        }

        _host.Content.Store.Loading.Streaming = false;

        // The ticks mix their own sound and drop it, as a desktop shot does, which opens no speakers.
        _host.Audio.Device.Pause();
        foreach (long _ in _frames.Playing(_host, ticks, shot: true))
        {
            await LoadWhole(_scene!);
        }

        await LoadWhole(_scene!);
        _frames.SettleForShot(_host);
        if (_host.Content.Failed is { Count: > 0 } failed)
        {
            throw new ContentException(failed);
        }
    }

    /// <summary>
    /// Loads everything the game has named, waiting for each fetch it starts, until nothing more is on its way. An
    /// item's content can name more, such as a model's textures, so it loads again after each wait.
    /// </summary>
    private async Task LoadWhole(SceneRenderer scene)
    {
        var arrivals = (_host.Content.Store.Files as CookedFolder)?.Objects.Arrivals;
        scene.Load(_host.Content);
        while (arrivals?.Pending() is { } pending)
        {
            await pending;
            scene.Load(_host.Content);
        }
    }

    /// <summary>The tab went to the background. Browsers stop its frames; a page on a timer still calls, and gets nothing.</summary>
    public void Hidden() => _hidden = true;

    /// <summary>The tab is back. Its next frame plays one tick at most, not the time it was away.</summary>
    public void Shown()
    {
        _hidden = false;
        _clock.Resume();
    }

    /// <summary>The canvas changed size, in its own pixels, which is what the interface lays out and the scene renders in.</summary>
    public void Resized(int width, int height)
    {
        _host.ScreenWidth = width;
        _host.ScreenHeight = height;
    }
}
