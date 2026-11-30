using Rendition;

namespace Super.Tests;

public sealed class WindowModeTests
{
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
