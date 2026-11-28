using Rendition.Gpu.Vulkan;
using Rendition.Vulkan;
using Silk.NET.Vulkan;

namespace Rendition.Gpu.Tests;

/// <summary>Buffers made with <see cref="GpuDevice.CreateBuffer"/> and filled with <see cref="GpuDevice.WriteBuffer"/>.</summary>
[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class GpuLayerBufferGpuTests(GpuFixture gpu)
{
    private const int Size = 64;
    private const BufferUsage Written = BufferUsage.CopyDestination | BufferUsage.CopySource;

    [Fact]
    public void A_written_buffer_reads_back_as_the_bytes_written()
    {
        int errors = gpu.ValidationErrors;
        using var device = new VulkanGpu(gpu.Context);
        var buffer = device.CreateBuffer(new BufferDescription(Size, Written));
        byte[] pattern = Pattern(Size);

        device.WriteBuffer(buffer, 0, pattern);
        device.Bridge.FlushWrites();

        Assert.Equal(pattern, Read(device, buffer));
        device.Destroy(buffer);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_write_at_an_offset_leaves_the_bytes_around_it_as_they_were()
    {
        int errors = gpu.ValidationErrors;
        using var device = new VulkanGpu(gpu.Context);
        var buffer = device.CreateBuffer(new BufferDescription(Size, Written));
        byte[] pattern = Pattern(Size);
        device.WriteBuffer(buffer, 0, pattern);
        device.Bridge.FlushWrites();

        var middle = Enumerable.Repeat((byte)7, 16).ToArray();
        device.WriteBuffer(buffer, 24, middle);
        device.Bridge.FlushWrites();

        byte[] bytes = Read(device, buffer);
        Assert.Equal(pattern[..24], bytes[..24]);
        Assert.Equal(middle, bytes[24..40]);
        Assert.Equal(pattern[40..], bytes[40..]);
        device.Destroy(buffer);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void Of_two_overlapping_writes_in_one_recording_the_later_one_lands()
    {
        int errors = gpu.ValidationErrors;
        using var device = new VulkanGpu(gpu.Context);
        var buffer = device.CreateBuffer(new BufferDescription(Size, Written));
        byte[] first = Pattern(Size);
        var second = Enumerable.Repeat((byte)9, 32).ToArray();
        device.WriteBuffer(buffer, 0, first);
        device.WriteBuffer(buffer, 16, second);
        device.Bridge.FlushWrites();

        byte[] bytes = Read(device, buffer);
        Assert.Equal(first[..16], bytes[..16]);
        Assert.Equal(second, bytes[16..48]);
        Assert.Equal(first[48..], bytes[48..]);
        device.Destroy(buffer);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void Destroying_a_buffer_before_its_write_lands_drops_the_write()
    {
        int errors = gpu.ValidationErrors;
        using var device = new VulkanGpu(gpu.Context);
        var buffer = device.CreateBuffer(new BufferDescription(Size, Written));
        device.WriteBuffer(buffer, 0, Pattern(Size));
        Assert.True(device.Bridge.Writing(buffer));

        device.Destroy(buffer);
        var retire = new List<IDisposable>();
        gpu.Context.SubmitAndWait(cmd => device.Bridge.RecordWrites(cmd, retire));

        Assert.Empty(retire);
        Assert.Equal(0, device.Bridge.WaitingWrites);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_write_past_the_end_throws()
    {
        using var device = new VulkanGpu(gpu.Context);
        var buffer = device.CreateBuffer(new BufferDescription(Size, Written));

        var error = Assert.Throws<ArgumentException>(() => device.WriteBuffer(buffer, 48, new byte[32]));

        Assert.Equal("32 bytes at 48 run past the end of a buffer of 64. (Parameter 'bytes')", error.Message);
        device.Destroy(buffer);
    }

    [Fact]
    public void A_write_not_in_whole_words_throws()
    {
        using var device = new VulkanGpu(gpu.Context);
        var buffer = device.CreateBuffer(new BufferDescription(Size, Written));

        var error = Assert.Throws<ArgumentException>(() => device.WriteBuffer(buffer, 2, new byte[8]));

        Assert.Equal("A buffer is written in whole 4-byte words, as WebGPU asks, but 8 bytes at 2 were given. (Parameter 'offset')", error.Message);
        device.Destroy(buffer);
    }

    [Fact]
    public void A_write_into_a_buffer_not_made_for_copies_throws()
    {
        using var device = new VulkanGpu(gpu.Context);
        var buffer = device.CreateBuffer(new BufferDescription(Size, BufferUsage.Vertex));

        var error = Assert.Throws<ArgumentException>(() => device.WriteBuffer(buffer, 0, new byte[8]));

        Assert.Equal("A buffer is written only when it is made with BufferUsage.CopyDestination. (Parameter 'buffer')", error.Message);
        device.Destroy(buffer);
    }

    private static byte[] Pattern(int size) => [.. Enumerable.Range(0, size).Select(i => (byte)(i * 3 + 1))];

    // Copies the buffer through the layer into one the CPU reads.
    private unsafe byte[] Read(VulkanGpu device, BufferId buffer)
    {
        using var readback = GpuBuffer.CreateHostVisible(gpu.Context, Size, BufferUsageFlags.TransferDstBit);
        var into = device.Bridge.Adopt(readback.Handle, Size);
        var commands = new CommandList();
        commands.CopyBuffer(buffer, 0, into, 0, Size);
        gpu.Context.SubmitAndWait(cmd => device.Bridge.Play(commands, cmd));
        device.Bridge.Release(into);
        return new ReadOnlySpan<byte>(readback.Mapped, Size).ToArray();
    }
}
