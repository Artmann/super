using System.Numerics;
using Rendition.Gpu.D3D12;
using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;

namespace Rendition.Gpu.Tests;

// Direct3D 12 on WARP, Windows' software device, which every Windows machine has, so these run without a Direct3D 12
// GPU. They make the device themselves, as GpuStarter does, rather than through a Renderer, which needs more than
// the backend has yet.
[Collection(Direct3D12Collection.Name)]
[Trait("Needs", "GPU")]
public sealed class D3D12StartGpuTests
{
    private const int Size = 64;

    [WindowsFact]
    public void A_warp_device_meets_the_floor_and_names_itself()
    {
        using var window = new GlfwSurface(Size);
        var start = Start(window);
        using var device = start.Device;

        // Declared after the device, so it goes first, as it uses the device.
        using var surface = start.Unclaimed;

        Assert.Contains("Microsoft Basic Render Driver", device.Abilities.Info.Name, StringComparison.Ordinal);
        Assert.Equal(GpuKind.Virtual, device.Abilities.Info.Kind);
        Assert.True(device.Abilities.MaterialTable);
        Assert.False(device.Abilities.Multiview);
        Assert.Equal("ray tracing runs on Vulkan only", device.Abilities.NoTraceReason);
    }

    [WindowsFact]
    public void A_lost_device_says_why_and_throws_as_a_lost_gpu()
    {
        using var window = new GlfwSurface(Size);
        var start = Start(window);
        using var device = start.Device;
        using var surface = start.Unclaimed;
        Assert.Null(device.Health.LostReason);
        Assert.Matches(@"^\d+\.\d+\.\d+\.\d+$", device.Abilities.Info.DriverVersion);

        Remove(((D3D12Gpu)device).Native.Device);

        Assert.Equal("DXGI_ERROR_DEVICE_REMOVED", device.Health.LostReason);
        var error = Assert.Throws<GpuLostException>(
            () => device.CreateTexture(new TextureDescription(Size, Size, GpuFormat.Rgba8Unorm, TextureUsage.Sampled)));
        Assert.Equal("DXGI_ERROR_DEVICE_REMOVED", error.Code);
    }

    // Needs a hardware GPU, as the crash record is kept for one and software devices are left out. A CI runner has none,
    // and leaves it out by its trait.
    [WindowsFact]
    [Trait("Needs", "HardwareGpu")]
    public void The_driver_check_names_the_fastest_gpu_and_its_driver_version()
    {
        var driver = Assert.NotNull(D3D12Driver.Fastest());

        Assert.False(string.IsNullOrWhiteSpace(driver.Name));
        Assert.DoesNotContain("Microsoft Basic Render Driver", driver.Name, StringComparison.Ordinal);
        Assert.Matches(@"^\d+\.\d+\.\d+\.\d+$", driver.Version);
        Assert.NotEqual("0.0.0.0", driver.Version);
    }

    [WindowsFact]
    [Trait("Speed", "Slow")]
    public void A_hidden_window_clears_to_a_colour()
    {
        using var window = new GlfwSurface(Size);
        var start = Start(window);
        using var device = start.Device;
        using var surface = start.CreateSurface(2, (Size, Size, true));
        surface.Configure(Size, Size, vsync: true, exclusive: false);

        var capture = ClearAndCapture(device, surface, new Vector4(1, 0, 0, 1));

        Assert.Equal((Size, Size), (capture.Width, capture.Height));
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, Centre(capture));
    }

    [WindowsFact]
    [Trait("Speed", "Slow")]
    public void A_zero_size_window_skips_the_resize()
    {
        using var window = new GlfwSurface(Size);
        var start = Start(window);
        using var device = start.Device;
        using var surface = start.CreateSurface(2, (Size, Size, true));

        // A minimised window reports a zero size; the swapchain keeps its images until the window has one again.
        surface.Configure(0, 0, vsync: false, exclusive: false);
        Assert.Equal((Size, Size), (surface.Width, surface.Height));
        surface.Configure(Size, Size, vsync: false, exclusive: false);

        var capture = ClearAndCapture(device, surface, new Vector4(0, 1, 0, 1));

        Assert.Equal(new byte[] { 0, 255, 0, 255 }, Centre(capture));
    }

    // Windows' own way to try a game's answer to a lost device.
    private static unsafe void Remove(ComPtr<ID3D12Device> device)
    {
        Assert.True(device.QueryInterface(out ComPtr<ID3D12Device5> newer) >= 0, "This Windows can't remove a device.");
        newer.RemoveDevice();
        newer.Dispose();
    }

    private static GpuStart Start(GlfwSurface window)
    {
        var options = new RendererOptions { Surface = window.Surface, Width = Size, Height = Size, UseWarp = true };
        return D3D12Start.Make(options, window.Surface.Win32Window);
    }

    // One frame as FramePresenter draws it, with only a clear in it, then the wait that lets its capture be read.
    private static FrameCapture ClearAndCapture(GpuDevice device, GpuSurface surface, Vector4 colour)
    {
        var retire = new List<IDisposable>();
        device.Queue.WaitFrame(0);
        surface.Collect(0);
        Assert.True(surface.Acquire(0, out var image));
        var capture = surface.RequestCapture();
        var list = device.Queue.BeginFrame(0, retire);
        surface.Begin(list);
        list.BeginRenderPass([new ColorTarget(image, LoadOp.Clear, colour)], null);
        list.EndPass();
        surface.End(list);
        device.Queue.SubmitFrame(0, retire, surface);
        Assert.True(surface.Present());

        device.Queue.WaitFrame(0);
        surface.Collect(0);
        Assert.True(capture.IsReady);
        return capture;
    }

    private static byte[] Centre(FrameCapture capture)
    {
        int at = (capture.Height / 2 * capture.Width + capture.Width / 2) * 4;
        return capture.Pixels[at..(at + 4)];
    }
}

/// <summary>A fact that runs only on Windows, the one place Direct3D 12 is.</summary>
internal sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute()
    {
        if (!OperatingSystem.IsWindows())
        {
            Skip = "Direct3D 12 runs on Windows only.";
        }
    }
}
