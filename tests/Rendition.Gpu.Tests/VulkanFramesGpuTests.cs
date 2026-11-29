using Rendition.Gpu.Vulkan;
using Rendition.Vulkan;
using Silk.NET.Vulkan;
using Semaphore = Silk.NET.Vulkan.Semaphore;

namespace Rendition.Gpu.Tests;

/// <summary>A frame recorded on <see cref="VulkanFrames"/>' command list, with Vulkan work at its place through <see cref="VulkanFrames.Native"/>.</summary>
[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
public sealed unsafe class VulkanFramesGpuTests(GpuFixture gpu)
{
    private const int Size = 64;

    [Fact]
    public void Work_recorded_through_Native_lands_between_what_the_list_held_before_and_after()
    {
        int errors = gpu.ValidationErrors;
        using var device = new VulkanGpu(gpu.Context);
        var read = device.CreateBuffer(new BufferDescription(Size, BufferUsage.CpuReads | BufferUsage.CopyDestination));
        var handle = device.Bridge.BufferOf(read).Handle;
        var bytes = new byte[Size];
        var (ready, done) = (Signalled(), Unsignalled());

        var list = device.Bridge.Frames.Begin(0, []);
        list.ClearBuffer(read, 0, Size);
        var cmd = device.Bridge.Frames.Native(list);
        var any = (PipelineStageFlags2.AllCommandsBit, AccessFlags2.MemoryReadBit | AccessFlags2.MemoryWriteBit);
        gpu.Context.Api.MemoryBarrier(cmd, any, any);
        gpu.Context.Api.CmdFillBuffer(cmd, handle, 0, Size / 2, 0x07070707u);
        gpu.Context.Api.MemoryBarrier(cmd, any, any);
        list.ClearBuffer(read, 0, 4);
        Assert.False(device.Read(read, bytes));
        device.Bridge.Frames.Submit(0, [], (ready, done));
        device.Bridge.Frames.Wait(0);

        Assert.True(device.Read(read, bytes));
        byte[] expected = [.. new byte[4], .. Enumerable.Repeat((byte)7, Size / 2 - 4), .. new byte[Size / 2]];
        Assert.Equal(expected, bytes);
        gpu.Context.Api.DestroySemaphore(gpu.Context.Device, ready, null);
        gpu.Context.Api.DestroySemaphore(gpu.Context.Device, done, null);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void Native_given_a_list_that_is_not_the_frame_being_recorded_throws()
    {
        using var device = new VulkanGpu(gpu.Context);
        device.Bridge.Frames.Begin(0, []);

        var thrown = Assert.Throws<InvalidOperationException>(() => device.Bridge.Frames.Native(new CommandList()));
        Assert.Equal("Native was given a list that is not the frame being recorded.", thrown.Message);
    }

    private Semaphore Unsignalled()
    {
        var info = new SemaphoreCreateInfo { SType = StructureType.SemaphoreCreateInfo };
        gpu.Context.Api.CreateSemaphore(gpu.Context.Device, &info, null, out var semaphore).Check();
        return semaphore;
    }

    // A semaphore an empty submit has signalled, standing for the window's image being there.
    private Semaphore Signalled()
    {
        var semaphore = Unsignalled();
        var signal = new SemaphoreSubmitInfo
        {
            SType = StructureType.SemaphoreSubmitInfo,
            Semaphore = semaphore,
            StageMask = PipelineStageFlags2.AllCommandsBit,
        };
        var submit = new SubmitInfo2 { SType = StructureType.SubmitInfo2, SignalSemaphoreInfoCount = 1, PSignalSemaphoreInfos = &signal };
        gpu.Context.Api.QueueSubmit2(gpu.Context.Queue, 1, &submit, default).Check();
        return semaphore;
    }
}
