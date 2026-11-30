namespace Super;

/// <summary>How a live desktop window is displayed.</summary>
public enum WindowMode
{
    Windowed,
    BorderlessFullscreen,
}

/// <summary>A window or monitor size in operating-system window units.</summary>
public readonly record struct WindowSize(int Width, int Height);

/// <summary>The monitor the window occupies most, in desktop coordinates.</summary>
public readonly record struct WindowMonitor(int X, int Y, WindowSize Size);

/// <summary>Controls the live desktop window. Ask for this service in the game constructor.</summary>
public sealed class GameDisplay
{
    private (WindowMode Mode, WindowSize? Size)? _requested;

    /// <summary>The mode applied by the desktop window.</summary>
    public WindowMode Mode { get; internal set; }

    /// <summary>The size of the desktop window, or null outside live desktop play.</summary>
    public WindowSize? Size { get; internal set; }

    /// <summary>The monitor containing the largest part of the window, or null without a desktop monitor.</summary>
    public WindowMonitor? Monitor { get; internal set; }

    /// <summary>
    /// Requests a mode for the next frame. Supply a size to resize a windowed window; otherwise its previous size
    /// is restored when leaving fullscreen. The browser and offline runs ignore requests.
    /// </summary>
    public void SetMode(WindowMode mode, WindowSize? size = null)
    {
        if (mode is not (WindowMode.Windowed or WindowMode.BorderlessFullscreen))
        {
            throw new ArgumentOutOfRangeException(nameof(mode));
        }

        if (size is { } requested && (mode != WindowMode.Windowed || requested.Width <= 0 || requested.Height <= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(size), "A positive size can only be set in windowed mode.");
        }

        _requested = (mode, size);
    }

    internal (WindowMode Mode, WindowSize? Size)? TakeRequest()
    {
        var request = _requested;
        _requested = null;
        return request;
    }
}
