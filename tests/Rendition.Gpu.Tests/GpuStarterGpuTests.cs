using Rendition.Gpu;

namespace Rendition.Gpu.Tests;

[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
[Trait("Needs", "Vulkan")]
public sealed class GpuStarterGpuTests
{
    [Fact]
    public void A_swapchain_vulkan_cant_make_counts_as_vulkan_not_starting()
    {
        using var window = ITestSurface.Create(64);
        // Validation, so a buffer or texture the stores left behind is reported when the device goes.
        var options = new RendererOptions { Surface = window.Surface, Width = 64, Height = 64, EnableValidation = true };
        SceneStores? made = null;
        long reservedWhileMade = 0;

        var error = Assert.Throws<GpuStartException>(() => GpuStarter.OnVulkan(options, stores =>
        {
            made = stores;
            reservedWhileMade = stores.Vulkan!.Memory.Reserved;
            throw new InvalidOperationException("Vulkan call failed: ErrorInitializationFailed");
        }));

        Assert.Equal("The window's swapchain couldn't be made: Vulkan call failed: ErrorInitializationFailed", error.Message);
        // Vulkan's stores were made first, so the failure came from the swapchain step.
        var vulkan = Assert.IsType<VulkanParts>(made?.Vulkan);
        // The context went: its allocator gave back every block the stores had reserved.
        Assert.True(reservedWhileMade > 0);
        Assert.Equal(0, vulkan.Memory.Reserved);
        // The stores and the tracing went before the device did, or the layer would have named what was left.
        Assert.Equal(0, made!.Gpu.Health.ValidationErrors);
    }
}
