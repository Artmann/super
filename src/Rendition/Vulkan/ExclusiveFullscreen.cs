using System.Runtime.InteropServices;
using Silk.NET.Core.Native;
using Silk.NET.GLFW;
using Silk.NET.Vulkan;
using Silk.NET.Vulkan.Extensions.EXT;

namespace Rendition.Vulkan;

/// <summary>
/// VK_EXT_full_screen_exclusive, on Windows: gives a swapchain the monitor to itself, as a fullscreen game has, or keeps
/// it from ever having it. With the monitor to itself, frames skip the desktop's compositor; without, switching to
/// another window is quick. Without the extension, as elsewhere than Windows, the driver decides alone.
/// </summary>
internal static unsafe partial class ExclusiveFullscreen
{
    public const string DeviceExtension = "VK_EXT_full_screen_exclusive";

    // The extension needs it to describe a surface's exclusive mode.
    public const string InstanceExtension = "VK_KHR_get_surface_capabilities2";

    private const uint MonitorDefaultToNearest = 2;

    /// <summary>
    /// Adds the instance extension the device extension needs, where the loader has it and the surface is a window on
    /// Windows. Says whether it did.
    /// </summary>
    public static bool AddInstanceExtension(Vk api, List<string> extensions, RendererSurface surface)
    {
        if (!OperatingSystem.IsWindows() || surface.Kind != RendererSurfaceKind.Glfw)
        {
            return false;
        }

        uint count = 0;
        api.EnumerateInstanceExtensionProperties((byte*)null, &count, null).Check();
        var properties = new ExtensionProperties[count];
        fixed (ExtensionProperties* first = properties)
        {
            api.EnumerateInstanceExtensionProperties((byte*)null, &count, first).Check();
            for (int i = 0; i < count; i++)
            {
                if (SilkMarshal.PtrToString((nint)first[i].ExtensionName) == InstanceExtension)
                {
                    extensions.Add(InstanceExtension);
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// What swapchains control their monitor through, or null without the extension or a window on Windows.
    /// </summary>
    public static ExclusiveAccess? Open(Vk api, Instance instance, Device device, bool supported, RendererSurface surface)
    {
        nint window = supported ? Win32Window(surface) : 0;
        return window != 0 && api.TryGetDeviceExtension(instance, device, out ExtFullScreenExclusive exclusive)
            ? new ExclusiveAccess(exclusive, window)
            : null;
    }

    /// <summary>The window's handle on Windows, for finding the monitor it's on, or zero.</summary>
    private static nint Win32Window(RendererSurface surface) =>
        OperatingSystem.IsWindows() && surface.Kind == RendererSurfaceKind.Glfw
            ? new GlfwNativeWindow(Glfw.GetApi(), (WindowHandle*)surface.GlfwWindow).Win32?.Hwnd ?? 0
            : 0;

    /// <summary>The monitor the window is mostly on, which a swapchain controlling its exclusive mode must name.</summary>
    public static nint MonitorOf(nint window) => MonitorFromWindow(window, MonitorDefaultToNearest);

    /// <summary>
    /// What a swapchain is made with: under the game's control on <paramref name="monitor"/> when it wants the monitor
    /// to itself, else never exclusive. The caller keeps both structs alive until the swapchain is made.
    /// </summary>
    public static void Describe(bool exclusive, nint monitor,
        out SurfaceFullScreenExclusiveInfoEXT info, out SurfaceFullScreenExclusiveWin32InfoEXT win32)
    {
        win32 = new SurfaceFullScreenExclusiveWin32InfoEXT
        {
            SType = StructureType.SurfaceFullScreenExclusiveWin32InfoExt,
            Hmonitor = monitor,
        };
        info = new SurfaceFullScreenExclusiveInfoEXT
        {
            SType = StructureType.SurfaceFullScreenExclusiveInfoExt,
            FullScreenExclusive = exclusive ? FullScreenExclusiveEXT.ApplicationControlledExt : FullScreenExclusiveEXT.DisallowedExt,
        };
    }

    /// <summary>
    /// Takes the monitor for the swapchain. Windows refuses while the window isn't in front or doesn't cover the
    /// monitor; then the frames go through the compositor as a borderless window's do, and this says false.
    /// </summary>
    public static bool Acquire(ExtFullScreenExclusive api, Device device, SwapchainKHR swapchain) =>
        api.AcquireFullScreenExclusiveMode(device, swapchain) == Result.Success;

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromWindow(nint window, uint flags);
}

/// <summary>VK_EXT_full_screen_exclusive on a device, and the window's handle on Windows. See <see cref="ExclusiveFullscreen"/>.</summary>
internal sealed record ExclusiveAccess(ExtFullScreenExclusive Api, nint Window);
