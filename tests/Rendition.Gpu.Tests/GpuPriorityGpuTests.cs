using Rendition.Vulkan;

namespace Rendition.Gpu.Tests;

/// <summary>
/// A device made with <see cref="GpuPriority.High"/> asks for a high priority queue, and still draws when the driver
/// refuses one, as NVIDIA's does for a process without special rights. The refused attempt is reported by the loader,
/// so the drawing is checked from after the device is made.
/// </summary>
[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
[Trait("Speed", "Slow")]
public sealed class GpuPriorityGpuTests(GpuFixture gpu)
{
    [Fact]
    public void A_normal_device_keeps_a_normal_priority_queue()
    {
        Assert.False(gpu.Context.Abilities.HighPriority);
    }

    [Fact]
    public void A_high_priority_device_draws_whether_or_not_the_driver_grants_it()
    {
        using var high = new GpuFixture(disableRayTracing: true, gpuPriority: GpuPriority.High);
        var context = high.Context;
        bool offered = VulkanDevice.GlobalPriorityExtensionIn(VulkanDevice.ExtensionNames(context.Api, context.PhysicalDevice)) is not null;
        int afterDevice = high.ValidationErrors;

        high.RenderOneFrame();

        Assert.True(offered || !context.Abilities.HighPriority, "A queue can't be high priority without the extension.");
        Assert.Equal(afterDevice, high.ValidationErrors);
    }
}
