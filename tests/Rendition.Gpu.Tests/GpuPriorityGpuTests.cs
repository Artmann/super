namespace Rendition.Gpu.Tests;

/// <summary>
/// A device made with <see cref="GpuPriority.High"/> draws whether the driver grants the high priority queue or
/// refuses it, as NVIDIA's does for a process without special rights. A refused attempt is reported by the loader, so
/// the drawing is checked from after the device is made.
/// </summary>
[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
[Trait("Speed", "Slow")]
public sealed class GpuPriorityGpuTests
{
    [Fact]
    public void A_high_priority_device_draws_without_validation_messages()
    {
        using var high = new GpuFixture(disableRayTracing: true, gpuPriority: GpuPriority.High);
        int afterDevice = high.ValidationErrors;

        high.RenderOneFrame();

        Assert.Equal(afterDevice, high.ValidationErrors);
    }
}
