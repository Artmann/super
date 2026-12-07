using Silk.NET.GLFW;
using Monitor = Silk.NET.GLFW.Monitor;

namespace Super;

/// <summary>Applies display requests on the desktop thread, between ticks and rendering.</summary>
internal sealed unsafe class WindowModes(OsWindow window)
{
    private WindowBounds _windowed;

    // The monitors the list in GameDisplay was read from, so it's only read again when they change.
    private readonly List<(nint Handle, WindowBounds Bounds)> _known = [];
    private Glfw Glfw => window.GlfwApi;
    private WindowHandle* Handle => window.NativeWindow;

    public void Update(GameDisplay display)
    {
        if (display.Mode != WindowMode.Windowed && Glfw.GetWindowMonitor(Handle) == null)
        {
            display.Mode = WindowMode.Windowed;
        }

        ReadMonitors(display);
        window.FollowSystemTheme();
        var bounds = Bounds();
        var monitor = FindMonitor(bounds);
        if (display.TakeRequest() is { } request && !window.Embedded)
        {
            Apply(display, request, bounds, monitor);
            bounds = Bounds();
            monitor = FindMonitor(bounds);
        }

        display.Size = bounds.Size;
        display.Framed = display.Mode == WindowMode.Windowed && Glfw.GetWindowAttrib(Handle, WindowAttributeGetter.Decorated);
        display.Monitor = MonitorBounds(monitor)?.Describe();
        display.MonitorIndex = IndexOf(monitor);
    }

    private void Apply(
        GameDisplay display,
        (WindowMode Mode, WindowSize? Size, int? Monitor) request,
        WindowBounds bounds,
        Monitor* current)
    {
        var target = request.Monitor is { } index && index < _known.Count ? (Monitor*)_known[index].Handle : current;
        var windowed = display.Mode == WindowMode.Windowed ? bounds : (WindowBounds?)null;
        if (request.Mode == WindowMode.BorderlessFullscreen)
        {
            if (display.Mode == request.Mode && target == current)
            {
                return;
            }

            if (DesktopMode(target) is not { } desktop || !CoverMonitor(target, windowed, desktop))
            {
                return;
            }
        }
        else if (request.Mode == WindowMode.Fullscreen)
        {
            if (DesktopMode(target) is not { } desktop)
            {
                return;
            }

            // No size keeps the fullscreen size in use, as it keeps a window's, so moving to another monitor keeps it.
            var size = request.Size ?? (display.Mode == WindowMode.Fullscreen ? bounds.Size : desktop.Size);
            var mode = desktop with { Size = size };
            if (display.Mode == request.Mode && target == current && mode.Size == bounds.Size)
            {
                return;
            }

            if (!CoverMonitor(target, windowed, mode))
            {
                return;
            }
        }
        else if (display.Mode != WindowMode.Windowed)
        {
            Frame();
            LeaveFullscreen(target, request.Size ?? _windowed.Size);
            KeepTitleBarOnScreen();
        }
        else
        {
            bool framed = Frame();
            Reshape(bounds, request.Size, target == current ? null : target);
            if (framed || request.Size is not null)
            {
                KeepTitleBarOnScreen();
            }
        }

        display.Mode = request.Mode;
    }

    /// <summary>Gives a window that opened borderless its title bar and frame. Says whether it had none.</summary>
    private bool Frame()
    {
        if (Glfw.GetWindowAttrib(Handle, WindowAttributeGetter.Decorated))
        {
            return false;
        }

        Glfw.SetWindowAttrib(Handle, WindowAttributeSetter.Decorated, true);
        return true;
    }

    /// <summary>
    /// Moves a window whose title bar is above or left of its monitor's work area into it, so it can still be dragged.
    /// A frame added to a window at the top of the screen grows upwards, off it.
    /// </summary>
    private void KeepTitleBarOnScreen()
    {
        if (Glfw.GetWindowAttrib(Handle, WindowAttributeGetter.Maximized) || Glfw.GetWindowMonitor(Handle) != null)
        {
            return;
        }

        var bounds = Bounds();
        var monitor = FindMonitor(bounds);
        if (monitor == null)
        {
            return;
        }

        Glfw.GetMonitorWorkarea(monitor, out int areaX, out int areaY, out _, out _);
        Glfw.GetWindowFrameSize(Handle, out int left, out int top, out _, out _);
        int x = Math.Max(bounds.X, areaX + left);
        int y = Math.Max(bounds.Y, areaY + top);
        if (x != bounds.X || y != bounds.Y)
        {
            Glfw.SetWindowPos(Handle, x, y);
        }
    }

    /// <summary>
    /// Goes fullscreen on a monitor in a video mode, saving the window's bounds if it was a window. Moving from one
    /// fullscreen monitor or mode to another passes none, which keeps those saved on the way in. GLFW switches the
    /// monitor to the supported mode nearest the one asked for, and back to the desktop's when the window leaves it.
    /// </summary>
    private bool CoverMonitor(Monitor* monitor, WindowBounds? windowed, VideoMode mode)
    {
        if (MonitorBounds(monitor) is not { } screen)
        {
            return false;
        }

        if (windowed is { } bounds)
        {
            _windowed = Restored(bounds);
        }

        if (Glfw.GetWindowMonitor(Handle) != monitor)
        {
            _desktop[(nint)monitor] = DesktopMode(monitor)!.Value;
        }

        Glfw.SetWindowMonitor(Handle, monitor, screen.X, screen.Y, mode.Size.Width, mode.Size.Height, mode.RefreshRate);
        return true;
    }

    // The desktop's mode of each monitor the window has been fullscreen on, since a monitor in another mode for the
    // window reports that mode instead.
    private readonly Dictionary<nint, VideoMode> _desktop = [];

    /// <summary>The monitor's mode when the window isn't fullscreen on it in a mode of its own.</summary>
    private VideoMode? DesktopMode(Monitor* monitor)
    {
        if (Glfw.GetWindowMonitor(Handle) == monitor && _desktop.TryGetValue((nint)monitor, out var desktop))
        {
            return desktop;
        }

        var mode = monitor == null ? null : Glfw.GetVideoMode(monitor);
        return mode == null ? null : new VideoMode(new WindowSize(mode->Width, mode->Height), mode->RefreshRate);
    }

    private readonly record struct VideoMode(WindowSize Size, int RefreshRate);

    private void LeaveFullscreen(Monitor* monitor, WindowSize size)
    {
        var place = PlaceOn(monitor, new WindowBounds(_windowed.X, _windowed.Y, size));
        Glfw.SetWindowMonitor(Handle, null, place.X, place.Y, size.Width, size.Height, 0);
    }

    /// <summary>Resizes a window, moves it to another monitor, or both. With neither, it's left alone.</summary>
    private void Reshape(WindowBounds bounds, WindowSize? size, Monitor* moveTo)
    {
        if (size is null && moveTo == null)
        {
            return;
        }

        bounds = Restored(bounds);
        var wanted = size ?? bounds.Size;
        Glfw.SetWindowSize(Handle, wanted.Width, wanted.Height);
        if (moveTo != null)
        {
            var place = PlaceOn(moveTo, bounds with { Size = wanted });
            Glfw.SetWindowPos(Handle, place.X, place.Y);
        }
    }

    /// <summary>The window's bounds out of the maximized state, so what's saved or resized is the normal window.</summary>
    private WindowBounds Restored(WindowBounds bounds)
    {
        if (!Glfw.GetWindowAttrib(Handle, WindowAttributeGetter.Maximized))
        {
            return bounds;
        }

        Glfw.RestoreWindow(Handle);
        return Bounds();
    }

    /// <summary>Where a window goes to be on this monitor: where it is if it already is, else in the middle.</summary>
    private WindowBounds PlaceOn(Monitor* monitor, WindowBounds windowBounds)
    {
        if (MonitorBounds(monitor) is not { } screen || screen.Overlap(windowBounds) > 0)
        {
            return windowBounds;
        }

        Glfw.GetMonitorWorkarea(monitor, out int x, out int y, out int width, out int height);
        return Centred(new WindowBounds(x, y, new WindowSize(width, height)), windowBounds.Size);
    }

    /// <summary>
    /// A window of this size in the middle of an area. One too big for the area starts at its top left corner,
    /// so its title bar can still be reached.
    /// </summary>
    internal static WindowBounds Centred(WindowBounds area, WindowSize size) => new(
        area.X + Math.Max((area.Size.Width - size.Width) / 2, 0),
        area.Y + Math.Max((area.Size.Height - size.Height) / 2, 0),
        size);

    private void ReadMonitors(GameDisplay display)
    {
        var monitors = Glfw.GetMonitors(out int count);
        bool changed = count != _known.Count;
        for (int i = 0; !changed && i < count; i++)
        {
            changed = _known[i] != ((nint)monitors[i], MonitorBounds(monitors[i]) ?? default);
        }

        if (!changed)
        {
            return;
        }

        _known.Clear();
        var list = new DisplayMonitor[count];
        for (int i = 0; i < count; i++)
        {
            var bounds = MonitorBounds(monitors[i]) ?? default;
            _known.Add(((nint)monitors[i], bounds));
            list[i] = new DisplayMonitor(Glfw.GetMonitorName(monitors[i]), bounds.Describe(), Sizes(monitors[i]));
        }

        display.Monitors = list;
    }

    private WindowSize[] Sizes(Monitor* monitor)
    {
        var modes = Glfw.GetVideoModes(monitor, out int count);
        var sizes = new WindowSize[count];
        for (int i = 0; i < count; i++)
        {
            sizes[i] = new WindowSize(modes[i].Width, modes[i].Height);
        }

        return Distinct(sizes);
    }

    /// <summary>Each size once, smallest first. A monitor lists a size once for every refresh rate and color depth.</summary>
    internal static WindowSize[] Distinct(IEnumerable<WindowSize> sizes) =>
        [.. sizes.Distinct().OrderBy(size => size.Width).ThenBy(size => size.Height)];

    private int? IndexOf(Monitor* monitor)
    {
        for (int i = 0; i < _known.Count; i++)
        {
            if (_known[i].Handle == (nint)monitor)
            {
                return i;
            }
        }

        return null;
    }

    private WindowBounds Bounds()
    {
        Glfw.GetWindowPos(Handle, out int x, out int y);
        Glfw.GetWindowSize(Handle, out int width, out int height);
        return new WindowBounds(x, y, new WindowSize(width, height));
    }

    private WindowBounds? MonitorBounds(Monitor* monitor)
    {
        var mode = monitor == null ? null : Glfw.GetVideoMode(monitor);
        if (mode == null)
        {
            return null;
        }

        Glfw.GetMonitorPos(monitor, out int x, out int y);
        return new WindowBounds(x, y, new WindowSize(mode->Width, mode->Height));
    }

    private Monitor* FindMonitor(WindowBounds windowBounds)
    {
        var attached = Glfw.GetWindowMonitor(Handle);
        if (attached != null)
        {
            return attached;
        }

        long most = 0;
        var chosen = Glfw.GetPrimaryMonitor();
        var monitors = Glfw.GetMonitors(out int count);
        for (int i = 0; i < count; i++)
        {
            if (MonitorBounds(monitors[i]) is not { } screen)
            {
                continue;
            }

            long overlap = screen.Overlap(windowBounds);
            if (overlap > most)
            {
                most = overlap;
                chosen = monitors[i];
            }
        }

        return chosen;
    }

    internal readonly record struct WindowBounds(int X, int Y, WindowSize Size)
    {
        public long Overlap(WindowBounds other)
        {
            int width = Math.Min(X + Size.Width, other.X + other.Size.Width) - Math.Max(X, other.X);
            int height = Math.Min(Y + Size.Height, other.Y + other.Size.Height) - Math.Max(Y, other.Y);
            return (long)Math.Max(width, 0) * Math.Max(height, 0);
        }

        public WindowMonitor Describe() => new(X, Y, Size);
    }
}
