using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Silk.NET.Vulkan;

namespace Super.Tests.GpuLayer;

public class VulkanExtentsTests
{
    [Fact]
    public void A_size_keeps_its_width_and_height_apart_going_to_vulkan_and_back()
    {
        var vulkan = new GpuExtent(3, 5).ToVulkan();

        Assert.Equal((3u, 5u), (vulkan.Width, vulkan.Height));
        Assert.Equal(new GpuExtent(7, 2), new Extent2D(7, 2).ToGpu());
    }
}
