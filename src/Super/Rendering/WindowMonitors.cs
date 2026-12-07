using Silk.NET.GLFW;
using Monitor = Silk.NET.GLFW.Monitor;

namespace Super;

/// <summary>The monitors, on the desktop thread: the list a game reads, and which of them a window is on.</summary>
internal sealed unsafe class WindowMonitors(OsWindow window)
{
    // The monitors the list in GameDisplay was read from, so it's only read again when they change.
    private readonly List<(nint Handle, WindowBounds Bounds)> _known = [];
    private Glfw Glfw => window.GlfwApi;

    /// <summary>Gives the display the list of monitors, the first time and whenever they change.</summary>
    public void Read(GameDisplay display)
    {
        var monitors = Glfw.GetMonitors(out int count);
        bool changed = count != _known.Count;
        for (int i = 0; !changed && i < count; i++)
        {
            changed = _known[i] != ((nint)monitors[i], Bounds(monitors[i]) ?? default);
        }

        if (!changed)
        {
            return;
        }

        _known.Clear();
        var list = new DisplayMonitor[count];
        for (int i = 0; i < count; i++)
        {
            var bounds = Bounds(monitors[i]) ?? default;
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

    /// <summary>Where the monitor is in the display's list.</summary>
    public int? IndexOf(Monitor* monitor)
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

    /// <summary>The monitor at this place in the display's list, or <paramref name="otherwise"/> without one.</summary>
    public Monitor* At(int? index, Monitor* otherwise) =>
        index is { } at && at < _known.Count ? (Monitor*)_known[at].Handle : otherwise;

    /// <summary>Where the monitor is on the desktop, at the size of its mode now.</summary>
    public WindowBounds? Bounds(Monitor* monitor)
    {
        var mode = monitor == null ? null : Glfw.GetVideoMode(monitor);
        if (mode == null)
        {
            return null;
        }

        Glfw.GetMonitorPos(monitor, out int x, out int y);
        return new WindowBounds(x, y, new WindowSize(mode->Width, mode->Height));
    }

    /// <summary>The monitor the window is fullscreen on, else the one most of it is on.</summary>
    public Monitor* Of(WindowBounds windowBounds)
    {
        var attached = Glfw.GetWindowMonitor(window.NativeWindow);
        if (attached != null)
        {
            return attached;
        }

        long most = 0;
        var chosen = Glfw.GetPrimaryMonitor();
        var monitors = Glfw.GetMonitors(out int count);
        for (int i = 0; i < count; i++)
        {
            if (Bounds(monitors[i]) is not { } screen)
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
}

/// <summary>A window's or a monitor's place and size on the desktop.</summary>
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
