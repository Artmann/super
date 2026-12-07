using Silk.NET.GLFW;
using Monitor = Silk.NET.GLFW.Monitor;

namespace Super;

/// <summary>Applies display requests on the desktop thread, between ticks and rendering.</summary>
internal sealed unsafe class WindowModes(OsWindow window)
{
    private WindowBounds _windowed;

    private readonly WindowMonitors _monitors = new(window);
    private Glfw Glfw => window.GlfwApi;
    private WindowHandle* Handle => window.NativeWindow;

    public void Update(GameDisplay display)
    {
        if (display.Mode != WindowMode.Windowed && Glfw.GetWindowMonitor(Handle) == null)
        {
            display.Mode = WindowMode.Windowed;
        }

        _monitors.Read(display);
        window.TitleBar?.Follow();
        var bounds = Bounds();
        var monitor = _monitors.Of(bounds);
        if (display.TakeRequest() is { } request && !window.Embedded)
        {
            Apply(display, request, bounds, monitor);
            bounds = Bounds();
            monitor = _monitors.Of(bounds);
        }

        display.Size = bounds.Size;
        display.Framed = display.Mode == WindowMode.Windowed && Glfw.GetWindowAttrib(Handle, WindowAttributeGetter.Decorated);
        display.Monitor = _monitors.Bounds(monitor)?.Describe();
        display.MonitorIndex = _monitors.IndexOf(monitor);
    }

    private void Apply(
        GameDisplay display,
        (WindowMode Mode, WindowSize? Size, int? Monitor) request,
        WindowBounds bounds,
        Monitor* current)
    {
        var target = _monitors.At(request.Monitor, current);
        bool applied = request.Mode switch
        {
            WindowMode.BorderlessFullscreen => GoBorderless(display.Mode, bounds, target, current),
            WindowMode.Fullscreen => GoFullscreen(display.Mode, request.Size, bounds, target, current),
            _ => GoWindowed(display.Mode, request.Size, bounds, target, current),
        };
        if (applied)
        {
            display.Mode = request.Mode;
        }
    }

    /// <summary>Covers the monitor at the desktop's own mode. Says whether anything changed.</summary>
    private bool GoBorderless(WindowMode from, WindowBounds bounds, Monitor* target, Monitor* current)
    {
        if (from == WindowMode.BorderlessFullscreen && target == current)
        {
            return false;
        }

        return DesktopMode(target) is { } desktop && CoverMonitor(target, from == WindowMode.Windowed ? bounds : null, desktop);
    }

    /// <summary>Takes the monitor in a mode of the size asked for. Says whether anything changed.</summary>
    private bool GoFullscreen(WindowMode from, WindowSize? size, WindowBounds bounds, Monitor* target, Monitor* current)
    {
        if (DesktopMode(target) is not { } desktop)
        {
            return false;
        }

        // No size keeps the fullscreen size in use, as it keeps a window's, so moving to another monitor keeps it.
        var mode = desktop with { Size = size ?? (from == WindowMode.Fullscreen ? bounds.Size : desktop.Size) };
        if (from == WindowMode.Fullscreen && target == current && mode.Size == bounds.Size)
        {
            return false;
        }

        return CoverMonitor(target, from == WindowMode.Windowed ? bounds : null, mode);
    }

    /// <summary>Leaves fullscreen for a window, or resizes and moves the window there is. Always true.</summary>
    private bool GoWindowed(WindowMode from, WindowSize? size, WindowBounds bounds, Monitor* target, Monitor* current)
    {
        bool framed = Frame();
        if (from != WindowMode.Windowed)
        {
            LeaveFullscreen(target, size ?? _windowed.Size);
            KeepTitleBarOnScreen();
            return true;
        }

        Reshape(bounds, size, target == current ? null : target);
        if (framed || size is not null)
        {
            KeepTitleBarOnScreen();
        }

        return true;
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
        var monitor = _monitors.Of(bounds);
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
        if (_monitors.Bounds(monitor) is not { } screen)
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
        if (_monitors.Bounds(monitor) is not { } screen || screen.Overlap(windowBounds) > 0)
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

    private WindowBounds Bounds()
    {
        Glfw.GetWindowPos(Handle, out int x, out int y);
        Glfw.GetWindowSize(Handle, out int width, out int height);
        return new WindowBounds(x, y, new WindowSize(width, height));
    }
}
