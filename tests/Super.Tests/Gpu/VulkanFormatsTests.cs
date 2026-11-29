using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Rendition.Vulkan;
using Silk.NET.Vulkan;

namespace Super.Tests.GpuLayer;

public class VulkanFormatsTests
{
    private static SurfaceFormatKHR Offered(Format format, ColorSpaceKHR space = ColorSpaceKHR.SpaceSrgbNonlinearKhr) =>
        new(format, space);

    [Fact]
    public void Every_swapchain_format_the_window_can_pick_maps_to_vulkan_and_back()
    {
        Assert.Equal([GpuFormat.Bgra8UnormSrgb, GpuFormat.Rgba8UnormSrgb], Swapchain.Formats);
        foreach (var format in Swapchain.Formats)
        {
            Assert.Equal(format, VulkanFormats.ToGpu(VulkanFormats.Of(format)));
        }
    }

    [Fact]
    public void The_window_formats_map_to_their_vulkan_formats()
    {
        Assert.Equal(Format.B8G8R8A8Srgb, VulkanFormats.Of(GpuFormat.Bgra8UnormSrgb));
        Assert.Equal(Format.B8G8R8A8Unorm, VulkanFormats.Of(GpuFormat.Bgra8Unorm));
        Assert.Equal(Format.R8G8B8A8Srgb, VulkanFormats.Of(GpuFormat.Rgba8UnormSrgb));
    }

    [Fact]
    public void Every_gpu_format_maps_to_vulkan_and_back_to_itself()
    {
        foreach (var format in Enum.GetValues<GpuFormat>())
        {
            Assert.Equal(format, VulkanFormats.ToGpu(VulkanFormats.Of(format)));
        }
    }

    [Fact]
    public void The_window_takes_bgra_srgb_over_rgba_srgb_whatever_order_the_display_offers_them()
    {
        var picked = Swapchain.Pick([Offered(Format.R8G8B8A8Srgb), Offered(Format.B8G8R8A8Srgb)]);

        Assert.Equal(Format.B8G8R8A8Srgb, picked.Format);
    }

    [Fact]
    public void The_window_falls_back_to_rgba_srgb_when_the_display_has_no_bgra_srgb()
    {
        var picked = Swapchain.Pick([Offered(Format.B8G8R8A8Unorm), Offered(Format.R8G8B8A8Srgb)]);

        Assert.Equal(Format.R8G8B8A8Srgb, picked.Format);
    }

    [Fact]
    public void The_window_never_takes_a_format_outside_the_srgb_colour_space()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            Swapchain.Pick([Offered(Format.B8G8R8A8Srgb, ColorSpaceKHR.SpaceExtendedSrgbLinearExt), Offered(Format.B8G8R8A8Unorm)]));

        Assert.Equal("The display does not offer an 8-bit sRGB swapchain format.", error.Message);
    }
}
