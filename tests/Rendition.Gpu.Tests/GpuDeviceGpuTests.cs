using Rendition.Gpu.Vulkan;

namespace Rendition.Gpu.Tests;

/// <summary>What the renderer asks of a <see cref="GpuDevice"/> beyond making things: one-off work and what it can do.</summary>
[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class GpuDeviceGpuTests(GpuFixture gpu)
{
    private const int Size = 16;

    [Fact]
    public void Work_submitted_now_runs_after_the_writes_before_it_and_before_the_work_after_it()
    {
        int errors = gpu.ValidationErrors;
        using var device = new VulkanGpu(gpu.Context);
        var source = device.CreateBuffer(new BufferDescription(Size, BufferUsage.CopySource | BufferUsage.CopyDestination));
        var middle = device.CreateBuffer(new BufferDescription(Size, BufferUsage.CopySource | BufferUsage.CopyDestination));
        var read = device.CreateBuffer(new BufferDescription(Size, BufferUsage.CpuReads | BufferUsage.CopyDestination));
        byte[] first = [.. Enumerable.Repeat((byte)42, Size)];
        var bytes = new byte[Size];

        device.WriteBuffer(source, 0, first);
        device.Queue.SubmitNow(list => list.Copy(source, 0, middle, 0, Size));
        // Lands before the second submit, so it would reach read if the first copy ran after it.
        device.WriteBuffer(source, 0, new byte[Size]);
        device.Queue.SubmitNow(list =>
        {
            list.Copy(middle, 0, read, 0, Size);
            Assert.False(device.Read(read, bytes));
        });

        Assert.True(device.Read(read, bytes));
        Assert.Equal(first, bytes);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void The_Vulkan_device_says_what_the_GPU_it_runs_on_can_do()
    {
        using var device = new VulkanGpu(gpu.Context);

        Assert.Equal(gpu.Context.Abilities.NoTraceReason, device.Abilities.NoTraceReason);
        Assert.Equal(gpu.Context.Abilities.Multiview, device.Abilities.Multiview);
        Assert.True(device.Abilities.MaterialTable);
        Assert.Equal(Rendition.Vulkan.VulkanStartup.Describe(gpu.Context), device.Abilities.Info);
        Assert.False(string.IsNullOrWhiteSpace(device.Abilities.Info.DriverVersion));
    }
}
