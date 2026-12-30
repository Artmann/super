using Rendition.Gpu;
using Silk.NET.GLFW;

namespace Rendition;

/// <summary>
/// What the renderer draws into: a window, or nothing a window shows. It names the window, not the graphics API, so
/// the renderer picks how to reach it.
/// </summary>
public sealed class RendererSurface
{
    private RendererSurface(RendererSurfaceKind kind, nint window, GpuStart? start = null)
    {
        Kind = kind;
        GlfwWindow = window;
        Start = start;
    }

    /// <summary>The texture drawn into, and the device it is on, for <see cref="RendererSurfaceKind.Texture"/>.</summary>
    internal Gpu.Vulkan.InnerTarget? Target { get; private init; }

    /// <summary>Makes <see cref="Target"/> again at another width and height, or null for every other kind.</summary>
    internal Func<int, int, Gpu.Vulkan.InnerTarget>? Remake { get; private init; }

    /// <summary>
    /// Draws into a texture another renderer made, on that renderer's Vulkan device, which the two then share. See
    /// <see cref="InnerRenderers.Create"/>. <paramref name="remake"/> makes the texture again at another size.
    /// </summary>
    internal static RendererSurface Into(in Gpu.Vulkan.InnerTarget target, Func<int, int, Gpu.Vulkan.InnerTarget> remake) =>
        new(RendererSurfaceKind.Texture, 0) { Target = target, Remake = remake };

    /// <summary>
    /// Draws into nothing a window shows. Each frame can still be read back with <see cref="Renderer.Capture"/>, which
    /// suits tests and machines without a display.
    /// </summary>
    public static RendererSurface Headless { get; } = new(RendererSurfaceKind.Headless, 0);

    internal RendererSurfaceKind Kind { get; }

    /// <summary>The GLFW window drawn into, for <see cref="RendererSurfaceKind.Glfw"/>.</summary>
    internal nint GlfwWindow { get; }

    /// <summary>
    /// The window's handle on Windows, which Direct3D 12 draws into and Vulkan's exclusive fullscreen finds the monitor
    /// by, or zero for anything else.
    /// </summary>
    internal unsafe nint Win32Window =>
        OperatingSystem.IsWindows() && Kind == RendererSurfaceKind.Glfw
            ? new GlfwNativeWindow(Glfw.GetApi(), (WindowHandle*)GlfwWindow).Win32?.Hwnd ?? 0
            : 0;

    /// <summary>The device made outside the renderer, for <see cref="RendererSurfaceKind.Device"/>.</summary>
    internal GpuStart? Start { get; }

    /// <summary>
    /// Draws into a GLFW window, made with no client API. GLFW must have been started with the renderer's Vulkan loader,
    /// as Super's window does.
    /// </summary>
    public static RendererSurface Window(nint glfwWindow) =>
        glfwWindow != 0
            ? new RendererSurface(RendererSurfaceKind.Glfw, glfwWindow)
            : throw new ArgumentException("The GLFW window is null.", nameof(glfwWindow));

    /// <summary>
    /// Draws into the page's canvas through WebGPU, in the browser. The page asks for the WebGPU device before the game
    /// starts, as Super's loader does; see docs/web.md.
    /// </summary>
    [System.Runtime.Versioning.SupportedOSPlatform("browser")]
    public static RendererSurface Canvas() => On(Gpu.Web.WebGpu.Start());

    /// <summary>Draws through a device made outside the renderer, which isn't Vulkan, into the surface it makes.</summary>
    internal static RendererSurface On(GpuStart start) => new(RendererSurfaceKind.Device, 0, start);
}

/// <summary>The kinds of <see cref="RendererSurface"/>.</summary>
internal enum RendererSurfaceKind
{
    Glfw,
    Headless,
    Device,
    Texture,
}
