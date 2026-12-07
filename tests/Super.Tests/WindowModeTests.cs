using Rendition;

namespace Super.Tests;

public sealed class WindowModeTests
{
    [Fact]
    public void A_negative_monitor_index_is_refused()
    {
        var display = new GameDisplay();

        var error = Assert.Throws<ArgumentOutOfRangeException>(
            () => display.SetMode(WindowMode.Windowed, monitor: -1));

        Assert.StartsWith("A monitor index can't be negative.", error.Message);
        Assert.Null(display.TakeRequest());
    }

    [Fact]
    public void Fullscreen_takes_a_size_and_borderless_fullscreen_does_not()
    {
        var display = new GameDisplay();

        display.SetMode(WindowMode.Fullscreen, new WindowSize(1280, 720), 1);

        Assert.Equal((WindowMode.Fullscreen, new WindowSize(1280, 720), 1), display.TakeRequest());
        Assert.Throws<ArgumentOutOfRangeException>(
            () => display.SetMode(WindowMode.BorderlessFullscreen, new WindowSize(1280, 720)));
    }

    [Fact]
    public void A_window_moved_to_an_area_lands_in_its_middle()
    {
        var area = new WindowModes.WindowBounds(1920, 40, new WindowSize(2560, 1400));

        var placed = WindowModes.Centred(area, new WindowSize(1600, 900));

        Assert.Equal(new WindowModes.WindowBounds(2400, 290, new WindowSize(1600, 900)), placed);
    }

    [Fact]
    public void A_window_bigger_than_the_area_starts_at_its_corner()
    {
        var area = new WindowModes.WindowBounds(1920, 40, new WindowSize(1280, 680));

        var placed = WindowModes.Centred(area, new WindowSize(1600, 900));

        Assert.Equal(new WindowModes.WindowBounds(1920, 40, new WindowSize(1600, 900)), placed);
    }

    [Fact]
    public void Monitor_sizes_are_listed_once_each_smallest_first()
    {
        WindowSize[] modes = [new(1920, 1080), new(1280, 720), new(1920, 1080), new(1280, 1024), new(1280, 720)];

        var sizes = WindowModes.Distinct(modes);

        Assert.Equal([new(1280, 720), new(1280, 1024), new(1920, 1080)], sizes);
    }

    [Fact]
    [Trait("Needs", "GPU")]
    public void Every_monitor_can_hold_the_window_and_fullscreen()
    {
        using var window = new OsWindow(new WindowSetup("Monitor test", 320, 240) { Hidden = true });
        var display = new GameDisplay();
        var switcher = new WindowModes(window);
        switcher.Update(display);
        Assert.NotEmpty(display.Monitors);

        for (int i = 0; i < display.Monitors.Count; i++)
        {
            var monitor = display.Monitors[i];
            Assert.NotEmpty(monitor.Name);
            Assert.Contains(monitor.Area.Size, monitor.Sizes);

            display.SetMode(WindowMode.BorderlessFullscreen, monitor: i);
            switcher.Update(display);
            Assert.Equal(i, display.MonitorIndex);
            Assert.Equal(monitor.Area.Size, display.Size);

            display.SetMode(WindowMode.Windowed, new WindowSize(320, 240), i);
            switcher.Update(display);
            Assert.Equal(i, display.MonitorIndex);
            Assert.Equal(new WindowSize(320, 240), display.Size);
        }

        var last = display.MonitorIndex;
        display.SetMode(WindowMode.Windowed, monitor: display.Monitors.Count);
        switcher.Update(display);
        Assert.Equal(last, display.MonitorIndex);
    }

    [Fact]
    [Trait("Needs", "GPU")]
    public void Window_modes_resize_the_surface_without_validation_messages()
    {
        using var window = new OsWindow(new WindowSetup("Window mode test", 320, 240) { Hidden = true });
        var display = new GameDisplay();
        var switcher = new WindowModes(window);
        switcher.Update(display);
        var original = Assert.IsType<WindowSize>(display.Size);
        var monitor = Assert.IsType<WindowMonitor>(display.Monitor);
        var (width, height) = window.FramebufferSize();

        using var renderer = new Renderer(new RendererOptions
        {
            Surface = RendererSurface.Window(window.Handle),
            Width = width,
            Height = height,
            EnableValidation = true,
        });
        renderer.Render(new FrameView { Width = width, Height = height, Off = RenderEffects.All }, []);

        display.SetMode(WindowMode.BorderlessFullscreen);
        switcher.Update(display);
        Assert.Equal(WindowMode.BorderlessFullscreen, display.Mode);
        Assert.Equal(monitor.Size, display.Size);
        (width, height) = window.FramebufferSize();
        renderer.Render(new FrameView { Width = width, Height = height, Off = RenderEffects.All }, []);

        display.SetMode(WindowMode.Windowed);
        switcher.Update(display);
        Assert.Equal(WindowMode.Windowed, display.Mode);
        Assert.Equal(original, display.Size);
        (width, height) = window.FramebufferSize();
        renderer.Render(new FrameView { Width = width, Height = height, Off = RenderEffects.All }, []);

        display.SetMode(WindowMode.Windowed, new WindowSize(480, 270));
        switcher.Update(display);
        Assert.Equal(new WindowSize(480, 270), display.Size);
        (width, height) = window.FramebufferSize();
        renderer.Capture(new FrameView { Width = width, Height = height, Off = RenderEffects.All }, [], out _, out _);
        Assert.Equal(0, renderer.ValidationErrors);
    }
}
