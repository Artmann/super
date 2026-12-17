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
        var options = new RendererOptions { Surface = window.Surface, Width = 64, Height = 64 };
        SceneStores? made = null;

        var error = Assert.Throws<GpuStartException>(() => GpuStarter.OnVulkan(options, stores =>
        {
            made = stores;
            throw new InvalidOperationException("Vulkan call failed: ErrorInitializationFailed");
        }));

        Assert.Equal("The window's swapchain couldn't be made: Vulkan call failed: ErrorInitializationFailed", error.Message);
        // Vulkan's stores were made first, so the failure came from the swapchain step.
        Assert.NotNull(made?.Vulkan);
    }
}
