using Rendition;

namespace Super;

/// <summary>
/// The real window: GLFW for the operating system (<see cref="OsWindow"/>), and Rendition for the picture. Plays a game
/// in it live (<see cref="WindowPlay"/>), or for a screenshot or a video (<see cref="WindowFrames"/>), a profile
/// (<see cref="WindowProfiler"/>) or a bake (<see cref="WindowBakes"/>).
/// </summary>
internal sealed class GameWindow : IDisposable
{
    private readonly OsWindow _window;
    private readonly SceneRenderer _scene;
    private readonly WindowFrames _frames;
    private readonly WindowCursor _cursor = new();

    /// <summary>What <c>auto</c> remembers of Vulkan crashing, for live play only; null otherwise.</summary>
    private readonly BackendHistory? _history;

    /// <summary>Done once GLFW has set up its joysticks, after which the main thread may ask about them.</summary>
    private readonly Task _joysticksReady;

    /// <summary>
    /// Opens the window and the renderer, which starts with <paramref name="graphics"/>' vsync, shadow resolution,
    /// render scale and upscaler. Without a window, recordings and profiles wait for the display whatever
    /// <see cref="GraphicsScreen.Vsync"/> says, and screenshots don't.
    /// </summary>
    public GameWindow(WindowSetup setup, Graphics graphics)
    {
        bool hidden = setup.Hidden;
        var backend = setup.Gpu ?? graphics.Screen.Backend;

        // Read once, here, so the window and the renderer see the same order. A backend picked by name ignores it.
        _history = setup.BackendRecordFolder is { } folder && backend == GpuBackend.Auto ? BackendHistory.Open(folder) : null;
        _window = new OsWindow(setup with { Backends = GpuBackends.Order(backend, _history) });

        // GLFW sets up its joysticks the first time it's asked about one, which on Windows lists every input device
        // through DirectInput and takes about a fifth of a second. Asked here, on a pool thread, that happens while the
        // renderer starts instead of holding up the first frame. GLFW wants joystick calls on the main thread, but this
        // one runs before the main thread makes any (GamepadPoll waits for it), and GLFW 3.4 ignores device changes
        // until its joysticks are set up. Nobody plays a hidden window, so it never asks.
        var glfw = _window.GlfwApi;
        _joysticksReady = hidden ? Task.CompletedTask : Task.Run(() => glfw.JoystickPresent(0));
        var (width, height) = _window.FramebufferSize();
        _scene = new SceneRenderer(new RendererOptions
        {
            Surface = RendererSurface.Window(_window.Handle),
            Width = width,
            Height = height,
            EnableValidation = setup.Validate,
            DisableVsync = !graphics.Screen.Vsync && !hidden,
            DisableRayTracing = setup.NoRayTracing,
            GpuPriority = setup.GpuPriority,
            Backend = backend,
            History = _history,
            ShadowResolution = graphics.Shadowing.ShadowResolution,
            RenderScale = graphics.Screen.RenderScale,
            Upscaler = graphics.Screen.Upscaler,
            // A window someone looks at, run from source, swaps in shaders as they are saved; see WindowPlay.
            LiveShaders = !hidden && ShaderWatch.CanWatch(ShaderWatch.DefaultFolder),
            PipelineCacheFile = setup.PipelineCacheFile,
        });
        _frames = new WindowFrames(_window.FramebufferSize, _scene, hidden);
    }

    /// <summary>
    /// The chunk bakes made on this machine, which play reads and writes. Set before <see cref="Run"/>; other runs read
    /// only cooked bakes.
    /// </summary>
    internal BakeCache? BakeCache
    {
        set => _scene.Baking.BakeCache = value;
    }

    /// <summary>
    /// What every frame shows when <c>--debug-view</c> asked for a view, or <see cref="Rendition.DebugView.None"/>
    /// when it didn't, and then the game's <see cref="Graphics.DebugView"/> decides. See <see cref="SceneRenderer.DebugView"/>.
    /// </summary>
    public DebugView DebugView
    {
        get => _frames.CommandLineDebugView;
        set
        {
            _frames.CommandLineDebugView = value;
            _scene.DebugView = value;
        }
    }

    /// <summary>Whether the GPU can trace rays.</summary>
    public bool CanTrace => _scene.Renderer.Gpu.CanTrace;

    /// <summary>Why <see cref="CanTrace"/> is false, or null when it is true.</summary>
    public string? NoTraceReason => _scene.Renderer.NoTraceReason;

    /// <summary>The GPU the game is drawn with.</summary>
    public GpuInfo Gpu => _scene.Renderer.Gpu;

    /// <summary>
    /// How many pixels the window has for each unit of its size: 2 on a Mac's Retina screen, where the window is sized
    /// in points, and 1 elsewhere, and in a hidden window, which asks for no Retina pixels.
    /// </summary>
    public float PixelsPerPoint => _window.PixelsPerPoint;

    /// <summary>
    /// Plays the game live until the window closes. When the GPU stops responding, a run that marked its Vulkan start
    /// records it, so the next start uses Direct3D 12, and the game exits at once with a line saying so, as waiting on a
    /// lost device can hang. <paramref name="link"/> lets another program look inside the game and pause it, and
    /// <paramref name="onGpuLost"/> is told of a lost GPU before the exit.
    /// </summary>
    public void Run(GameLoop host, GameDisplay display, GameLink? link = null, Action<GpuLoss>? onGpuLost = null)
    {
        var watch = _history is { Marked: true } ? new BackendWatch(TimeProvider.System, _history) : null;
        try
        {
            new WindowPlay(_window, _scene, _frames, _cursor, _frames.Hidden, _joysticksReady) { Watch = watch, Link = link }.Run(host, display);

            // Closed without a crash, so quitting in the first seconds doesn't count as one.
            watch?.Closed();
        }
        catch (GpuLostException lost)
        {
            if (_history?.Failed(GpuLostException.Reason) == true)
            {
                Console.Error.WriteLine("The GPU stopped responding on Vulkan. The next start will use Direct3D 12.");
            }

            var loss = new GpuLoss(_scene.Renderer.Gpu, lost, _scene.Renderer.Stats.GpuLostReason);
            Console.Error.WriteLine(loss);
            loss.Tell(onGpuLost, Console.Error);
            Environment.Exit(1);
        }
    }

    /// <summary>
    /// Plays the given number of ticks and saves the picture. Returns the validation message count.
    /// <paramref name="probeFrames"/> is the most frames it waits for the light probes, when <c>--probe-frames</c> gave one.
    /// </summary>
    public int Screenshot(GameLoop host, long ticks, string path, bool neutralLut = false, int? probeFrames = null) =>
        _frames.Screenshot(host, ticks, path, neutralLut, probeFrames);

    /// <summary>
    /// Plays the request's ticks, then saves a video of its frames at its rate. Returns the frames saved and the
    /// validation message count.
    /// </summary>
    public (int Frames, int Problems) Record(GameLoop host, GameDisplay display, RecordRequest request) => _frames.Record(host, display, request);

    /// <summary>Plays the asked ticks, then measures the asked frames and writes a report.</summary>
    public void Profile(GameLoop host, ProfileRequest request) => new WindowProfiler(_window, _scene, _frames).Profile(host, request);

    /// <summary>See <see cref="WindowBakes.Bake"/>.</summary>
    public int Bake(GameLoop host, long ticks, BakeQuality quality, string folder, out int failed) =>
        new WindowBakes(_window, _scene, _frames).Bake(host, ticks, quality, folder, out failed);

    /// <summary>See <see cref="WindowBakes.BakeCheck"/>.</summary>
    public int BakeCheck(GameLoop host, long ticks) => new WindowBakes(_window, _scene, _frames).BakeCheck(host, ticks);

    public void Dispose()
    {
        unsafe
        {
            _cursor.Release(_window.GlfwApi, _window.NativeWindow);
        }

        _scene.Dispose();

        // Ending GLFW while it sets up its joysticks would pull the library out from under that thread.
        _joysticksReady.Wait();
        _window.Dispose();
    }
}
