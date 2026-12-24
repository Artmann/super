namespace Super;

/// <summary>How a live desktop window is displayed.</summary>
public enum WindowMode
{
    Windowed,
    /// <summary>Covers the monitor at the desktop's size, so switching to and from other windows is quick.</summary>
    BorderlessFullscreen,
    /// <summary>
    /// Covers the monitor and switches it to the size asked for (see <see cref="GameDisplay.SetMode"/>). Leaving it, or switching to
    /// another window, puts the desktop's size back. On Windows the renderer also takes the monitor to itself
    /// (<see cref="Rendition.RenderSettings.ExclusiveFullscreen"/>), so frames skip the desktop's compositor.
    /// </summary>
    Fullscreen,
}

/// <summary>A window or monitor size in operating-system window units.</summary>
public readonly record struct WindowSize(int Width, int Height);

/// <summary>The monitor the window occupies most, in desktop coordinates.</summary>
public readonly record struct WindowMonitor(int X, int Y, WindowSize Size);

/// <summary>A monitor the window can be shown on.</summary>
/// <param name="Name">The operating system's name for it. Two monitors of the same model can share a name.</param>
/// <param name="Area">Where it is on the desktop and its current size.</param>
/// <param name="Sizes">The sizes it supports, smallest first. Each width and height pair is listed once.</param>
public sealed record DisplayMonitor(string Name, WindowMonitor Area, IReadOnlyList<WindowSize> Sizes);

/// <summary>Controls the live desktop window. Ask for this service in the game constructor.</summary>
public sealed class GameDisplay
{
    private (WindowMode Mode, WindowSize? Size, int? Monitor)? _requested;
    private float _uiScale = 1f;
    private bool _redraw;

    /// <summary>The mode applied by the desktop window.</summary>
    public WindowMode Mode { get; internal set; }

    /// <summary>
    /// Whether the desktop window has a title bar and frame. A window opened with <see cref="GameOptions.Borderless"/>
    /// has none until a windowed mode is requested. False in fullscreen and outside live desktop play.
    /// </summary>
    public bool Framed { get; internal set; }

    /// <summary>The size of the desktop window, or null outside live desktop play.</summary>
    public WindowSize? Size { get; internal set; }

    /// <summary>The monitor containing the largest part of the window, or null without a desktop monitor.</summary>
    public WindowMonitor? Monitor { get; internal set; }

    /// <summary>The connected monitors, empty outside live desktop play.</summary>
    public IReadOnlyList<DisplayMonitor> Monitors { get; internal set; } = [];

    /// <summary>Where <see cref="Monitor"/> is in <see cref="Monitors"/>, or null without a desktop monitor.</summary>
    public int? MonitorIndex { get; internal set; }

    /// <summary>
    /// How many times bigger the interface is drawn, as <see cref="GameOptions.UiScale"/> starts it. Set it while the
    /// game runs, such as from an options screen or when the window's size changes, and the interface lays itself
    /// out again for the next frame. A scale set in the game's constructor is the one it starts with, in place of
    /// <see cref="GameOptions.UiScale"/>; <c>--ui-scale</c> still overrides both. One unit of the interface covers
    /// this many pixels times <see cref="PixelsPerPoint"/>. See <see cref="Ui.UiTree.Scale"/>. The starting scale is
    /// applied once the game is made, so in its constructor and in Load this still reads 1.
    /// </summary>
    public float UiScale
    {
        get => (Interface?.Scale ?? _uiScale) / PixelsPerPoint;
        set
        {
            Ui.InterfaceScale.Check(value);
            UiScaleSet = true;
            _uiScale = value * PixelsPerPoint;
            Interface?.Scale = _uiScale;
        }
    }

    /// <summary>
    /// How many pixels the window has for each unit of its size: 2 on a Mac's Retina screen and 1 elsewhere. The
    /// interface is drawn this many times bigger on top of <see cref="UiScale"/>, so it looks the same size on every
    /// screen. A game that wants a whole number of pixels for each unit divides its scale by this.
    /// </summary>
    public float PixelsPerPoint { get; internal set; } = 1f;

    /// <summary>The interface <see cref="UiScale"/> scales. The game loop sets it before it makes the game.</summary>
    internal Ui.UiTree? Interface { get; set; }

    /// <summary>Whether the game has set <see cref="UiScale"/>, so the scale it starts with is its own.</summary>
    internal bool UiScaleSet { get; private set; }

    /// <summary>
    /// Requests a mode for the next frame. Supply a size to resize a windowed window; otherwise its previous size
    /// is restored when leaving fullscreen. In <see cref="WindowMode.Fullscreen"/> the size is the monitor's new
    /// resolution, one of its <see cref="DisplayMonitor.Sizes"/>; a size it doesn't list gets the nearest it has.
    /// Without one, fullscreen keeps the size it has, or takes the desktop's when coming from another mode. Supply an
    /// index into <see cref="Monitors"/> to show the window or fullscreen on that monitor; an index past the end, as
    /// after a monitor is unplugged, leaves the monitor as it is. Windowed mode gives the window a title bar and
    /// frame, so the player can move it, even one that opened borderless. The browser and offline runs ignore
    /// requests.
    /// </summary>
    public void SetMode(WindowMode mode, WindowSize? size = null, int? monitor = null)
    {
        if (mode is not (WindowMode.Windowed or WindowMode.BorderlessFullscreen or WindowMode.Fullscreen))
        {
            throw new ArgumentOutOfRangeException(nameof(mode));
        }

        if (size is { } requested && (mode == WindowMode.BorderlessFullscreen || requested.Width <= 0 || requested.Height <= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(size),
                "A positive size can only be set in windowed or fullscreen mode.");
        }

        if (monitor < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(monitor), "A monitor index can't be negative.");
        }

        _requested = (mode, size, monitor);
    }

    /// <summary>
    /// Asks for a frame while <see cref="GraphicsScreen.DrawOnDemand"/> is on: call it when something your Draw shows
    /// has changed, and on every tick while something moves. Frames then go on until the picture has settled, about
    /// 50 of them, or more while light probes fill in or the exposure adapts. Calling it again before then is fine, and
    /// it does nothing with the setting off, without a window, in a browser, or in an inner game.
    /// </summary>
    public void Redraw() => _redraw = true;

    /// <summary>
    /// Ends live desktop play after the frame in progress, as closing the window does: the game is disposed and
    /// <c>Game.Run</c> returns. Call this rather than ending the process, which skips the engine's shutdown. The
    /// browser and offline runs ignore it.
    /// </summary>
    public void Quit() => QuitRequested = true;

    /// <summary>Whether <see cref="Quit"/> was called.</summary>
    internal bool QuitRequested { get; private set; }

    /// <summary>Whether <see cref="Redraw"/> was called since the last take.</summary>
    internal bool TakeRedraw()
    {
        bool asked = _redraw;
        _redraw = false;
        return asked;
    }

    internal (WindowMode Mode, WindowSize? Size, int? Monitor)? TakeRequest()
    {
        var request = _requested;
        _requested = null;
        return request;
    }
}
