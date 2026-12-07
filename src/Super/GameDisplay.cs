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

    internal (WindowMode Mode, WindowSize? Size, int? Monitor)? TakeRequest()
    {
        var request = _requested;
        _requested = null;
        return request;
    }
}
