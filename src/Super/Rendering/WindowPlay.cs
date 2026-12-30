using System.Diagnostics;
using Rendition;
using Silk.NET.GLFW;

namespace Super;

/// <summary>
/// Live play in a window: the game loop, with the player's input, missing lighting baked in the background, and shaders
/// swapped in as they are saved. Screenshots, recordings, profiles and bakes never get here.
/// </summary>
internal sealed class WindowPlay(OsWindow window, SceneRenderer scene, WindowFrames frames, WindowCursor cursor, bool hidden, Task joysticksReady)
{
    /// <summary>How long a bake that arrives on screen fades in during play.</summary>
    internal const float PlayBakeFadeSeconds = 0.5f;

    private readonly AutoBakeSwitch _autoBake = new();
    private readonly WindowModes _modes = new(window);
    private readonly GamepadPoll _gamepad = new(window.GlfwApi, joysticksReady);

    // Holds the window's callbacks, which GLFW only points at, for as long as the game plays.
    private WindowInputFeed? _feed;
    private GlfwCallbacks.WindowRefreshCallback? _onDamaged;
    private double _last;
    private double _played;
    private long _ticks;

    /// <summary>Clears the "starting on Vulkan" mark once play has drawn for a while, when this run wrote one.</summary>
    public BackendWatch? Watch { get; init; }

    /// <summary>What lets another program look inside the game and pause it, or null when nothing may.</summary>
    public GameLink? Link { get; init; }

    /// <summary>The game loop: runs whatever ticks are due, then draws one frame, until the window closes or the game quits.</summary>
    public void Run(GameLoop host, GameDisplay display)
    {
        var clock = new FixedStepClock(host.Time.TicksPerSecond);
        var realTime = Stopwatch.StartNew();
        var onDemand = new FramesOnDemand(host, display);
        Start(host, onDemand);
        if (!hidden)
        {
            _modes.Update(display);
        }

        var limiter = new FrameLimiter(TimeProvider.System);
        IDisposable? fineSleep = null;

        // From source, a saved shader is compiled and swapped in while the game runs. A shipped game has no sources.
        using var shaders = hidden ? null : ShaderWatch.Start(ShaderWatch.DefaultFolder, scene.Renderer.Gpu.Backend, Console.WriteLine);
        try
        {
            while (!window.ShouldClose && !display.QuitRequested)
            {
                ReloadSavedShaders(shaders, onDemand);
                int limit = PlayFrame(host, clock, realTime, display, onDemand);
                if (limit > 0)
                {
                    fineSleep ??= FrameLimiter.FineSleep();
                }

                FrameLimiter.Wait(limiter.Next(limit));
            }
            // Shutting down the renderer and the game takes a moment, so the window goes first and closing feels instant.
            window.Hide();
        }
        finally
        {
            fineSleep?.Dispose();
        }
    }

    /// <summary>Listens to the window, and to the player unless a script plays, and turns on what only play does.</summary>
    private void Start(GameLoop host, FramesOnDemand onDemand)
    {
        unsafe
        {
            _onDamaged = _ => onDemand.Note();
            window.GlfwApi.SetWindowRefreshCallback(window.NativeWindow, _onDamaged);
        }

        if (host.Script is null)
        {
            _feed = new WindowInputFeed(window, host.Input, host.Stats);
            _feed.Listen();
        }

        // Only here can a player see a loading screen, and only here may real time decide its length.
        host.Content.Store.Loading.Streaming = true;
        host.Content.Data.Live.GoLive();

        // Only here is missing lighting baked as it appears, and only here does a bake that arrives fade in.
        scene.Renderer.Baking.FadeSeconds = PlayBakeFadeSeconds;
        _autoBake.TurnOn();
        host.DrawSteps.Interface.ShowsBakes = true;
        ApplyAutoBake(host);
    }

    /// <summary>
    /// Takes in what happened, plays the ticks due and draws a frame, if one is due. Returns how many times a second to
    /// come back here at most, or 0 for no limit.
    /// </summary>
    private unsafe int PlayFrame(GameLoop host, FixedStepClock clock, Stopwatch realTime, GameDisplay display, FramesOnDemand onDemand)
    {
        // The window's own focus, so a script playing still saves power in the background.
        bool focused = window.HasFocus;
        window.PollEvents();
        if (host.Script is null)
        {
            _gamepad.Poll(host.Input);
        }

        _feed?.PollFocus();
        onDemand.NoteInput();
        bool draws = host.Graphics.Screen.Draws(focused);

        double now = realTime.Elapsed.TotalSeconds;
        double step = Math.Max(0, now - _last - host.Capture.TakeWaited().TotalSeconds);
        _last = now;

        host.Content.Store.Loading.UploadBudget = TimeSpan.FromMilliseconds(host.Graphics.Screen.UploadBudget);

        Step(host, clock, step, onDemand);
        UpdateDisplay(display);

        cursor.Apply(window.GlfwApi, window.NativeWindow, host.Input, host.Ui.Scale, focused);

        // Nothing goes to the GPU, so streaming and bakes wait for the window to come back.
        if (!draws)
        {
            host.Capture.FollowLive(TickedSeconds(host, clock), null);
            onDemand.Note();
        }
        else if (!DrawFrame(host, clock, focused, onDemand))
        {
            // With no frame to draw, the loop wakes once a tick, so the game keeps its pace without spinning.
            return host.Time.TicksPerSecond;
        }

        return host.Graphics.Screen.FrameLimit(focused, host.Time.TicksPerSecond);
    }

    /// <summary>Plays the ticks due, or what a program on the link asks for.</summary>
    private void Step(GameLoop host, FixedStepClock clock, double seconds, FramesOnDemand onDemand)
    {
        _ticks += Link?.Step(clock, seconds) ?? host.Step(clock, seconds);
        if (Link is { Paused: true })
        {
            // It can be a step on at any time, which a window that rests wouldn't show.
            onDemand.Note();
        }
        else
        {
            _played += seconds;
        }
    }

    /// <summary>Draws and shows a frame, unless the window rests. Returns whether it did.</summary>
    private bool DrawFrame(GameLoop host, FixedStepClock clock, bool focused, FramesOnDemand onDemand)
    {
        host.DrawSteps.Interface.BakeProgress = scene.Renderer.Baking.Progress;
        scene.Renderer.DrawOnDemand(host.Graphics.Screen.DrawOnDemand);
        if (!onDemand.WantsFrame(window.FramebufferSize(), focused, scene.Renderer.CatchingUp() || scene.Baking.Written.Any, clock.Blend))
        {
            Watch?.Presented();
            return false;
        }

        frames.Draw(host, clock.Blend);
        host.Stats.LightingSettled = !scene.Renderer.CatchingUp();
        onDemand.Drew(scene.Renderer.SettleSeconds());
        ApplyAutoBake(host);
        frames.Show(host, (float)_played, TickedSeconds(host, clock));
        Watch?.Presented();
        return true;
    }

    /// <summary>
    /// How long play has gone on by its ticks. A recording's sound is mixed a tick at a time, so its pictures keep to
    /// this too, not to the real time.
    /// </summary>
    private double TickedSeconds(GameLoop host, FixedStepClock clock) => (_ticks + clock.Blend) / host.Time.TicksPerSecond;

    /// <summary>Applies the game's display requests to a window someone sees, and tells the renderer of the mode.</summary>
    private void UpdateDisplay(GameDisplay display)
    {
        if (hidden)
        {
            return;
        }

        _modes.Update(display);

        // Fullscreen has the monitor to itself through the swapchain, so its frames skip the compositor.
        scene.Renderer.Settings.ExclusiveFullscreen = display.Mode == WindowMode.Fullscreen;
    }

    /// <summary>
    /// Swaps in the shaders that were saved and compiled since the last frame. A shader that needs something the
    /// running game didn't set up, such as a new texture, can fail here; the game then keeps the old one.
    /// </summary>
    private void ReloadSavedShaders(ShaderWatch? shaders, FramesOnDemand onDemand)
    {
        if (shaders?.TakeChanged() is not { Count: > 0 } changed)
        {
            return;
        }

        onDemand.Note();
        try
        {
            scene.Renderer.Assets.ReloadShaders(changed);
        }
        catch (Exception e)
        {
            Console.WriteLine($"Could not swap in {string.Join(", ", changed.Order())}, so the game keeps the old one: {e.Message}");
        }
    }

    private static DevSettings? DevOf(GameLoop host) =>
        host.Content.Store.Files is CookedFolder { Dev: { Roots.Length: > 0 } dev } ? dev : null;

    /// <summary>
    /// Hands the renderer what to bake by itself, from <see cref="GraphicsBaking.BakeOnArrival"/> and
    /// <see cref="GraphicsBaking.BakeBudget"/>, the first time and whenever either changes. Unchanged, the renderer keeps the
    /// same <see cref="Rendition.AutoBake"/>, since a new one would start its queue again. Called between frames, as
    /// setting it waits for the GPU the first time.
    /// </summary>
    private void ApplyAutoBake(GameLoop host)
    {
        if (!_autoBake.Changed(host.Graphics))
        {
            return;
        }

        var dev = DevOf(host);
        scene.Baking.BakeOnArrival(AutoBakePolicy.For(dev, scene.Renderer.Gpu.CanTrace, host.Graphics));

        // From source, a GPU that can't trace says once why the lighting stays live; a player isn't told.
        scene.Baking.SaysWhyNotBaking = host.Graphics.Baking.BakeOnArrival && !scene.Renderer.Gpu.CanTrace && dev is not null;
    }
}
