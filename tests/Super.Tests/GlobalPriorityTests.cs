using Rendition.Vulkan;

namespace Super.Tests;

public class GlobalPriorityTests
{
    [Fact]
    public void Prefers_the_KHR_extension_when_the_driver_lists_both()
    {
        var both = new HashSet<string> { "VK_EXT_global_priority", "VK_KHR_global_priority" };

        Assert.Equal("VK_KHR_global_priority", VulkanDevice.GlobalPriorityExtensionIn(both));
    }

    [Fact]
    public void Falls_back_to_the_EXT_extension_on_an_older_driver()
    {
        var older = new HashSet<string> { "VK_KHR_swapchain", "VK_EXT_global_priority" };

        Assert.Equal("VK_EXT_global_priority", VulkanDevice.GlobalPriorityExtensionIn(older));
    }

    [Fact]
    public void Has_no_extension_when_the_driver_lists_neither()
    {
        var neither = new HashSet<string> { "VK_KHR_swapchain", "VK_EXT_global_priority_query" };

        Assert.Null(VulkanDevice.GlobalPriorityExtensionIn(neither));
    }
}
