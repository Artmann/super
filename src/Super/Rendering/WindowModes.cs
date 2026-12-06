using Silk.NET.GLFW;
using Monitor = Silk.NET.GLFW.Monitor;

namespace Super;

/// <summary>Applies display requests on the desktop thread, between ticks and rendering.</summary>
internal sealed unsafe class WindowModes(OsWindow window)
{
    private WindowBounds _windowed;
    private Glfw Glfw => window.GlfwApi;
    private WindowHandle* Handle => window.NativeWindow;

    public void Update(GameDisplay display)
    {
        if (display.Mode == WindowMode.BorderlessFullscreen && Glfw.GetWindowMonitor(Handle) == null)
        {
            display.Mode = WindowMode.Windowed;
        }

        var bounds = Bounds();
        var monitor = FindMonitor(bounds);
        if (display.TakeRequest() is { } request && !window.Embedded)
        {
            Apply(display, request, bounds, monitor);
            bounds = Bounds();
            monitor = FindMonitor(bounds);
        }

        display.Size = bounds.Size;
        display.Monitor = MonitorBounds(monitor)?.Describe();
    }

    private void Apply(GameDisplay display, (WindowMode Mode, WindowSize? Size) request, WindowBounds bounds, Monitor* monitor)
    {
        if (request.Mode == WindowMode.BorderlessFullscreen)
        {
            if (display.Mode == request.Mode || MonitorBounds(monitor) is not { } screen)
            {
                return;
            }

            // Restore the normal window size before saving it, so leaving fullscreen restores a usable window.
            if (Glfw.GetWindowAttrib(Handle, WindowAttributeGetter.Maximized))
            {
                Glfw.RestoreWindow(Handle);
                bounds = Bounds();
            }

            _windowed = bounds;
            var mode = Glfw.GetVideoMode(monitor);
            Glfw.SetWindowMonitor(Handle, monitor, screen.X, screen.Y, screen.Size.Width, screen.Size.Height, mode->RefreshRate);
        }
        else if (display.Mode == WindowMode.BorderlessFullscreen)
        {
            var size = request.Size ?? _windowed.Size;
            Glfw.SetWindowMonitor(Handle, null, _windowed.X, _windowed.Y, size.Width, size.Height, 0);
        }
        else if (request.Size is { } size)
        {
            if (Glfw.GetWindowAttrib(Handle, WindowAttributeGetter.Maximized))
            {
                Glfw.RestoreWindow(Handle);
            }

            Glfw.SetWindowSize(Handle, size.Width, size.Height);
        }

        display.Mode = request.Mode;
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

    private readonly record struct WindowBounds(int X, int Y, WindowSize Size)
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
