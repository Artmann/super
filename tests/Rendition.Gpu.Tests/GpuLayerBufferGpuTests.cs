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
    public void A_buffer_written_again_and_again_reuses_one_staging_block()
    {
        int errors = gpu.ValidationErrors;
        var staging = new StagingPool(gpu.Context);
        using var buffers = new VulkanBuffers(gpu.Context, new IdTable<AdoptedBuffer>(), staging);
        var buffer = buffers.Create(new BufferDescription(Size, Written));

        for (byte pass = 1; pass <= 5; pass++)
        {
            buffers.Write(buffer, 0, Enumerable.Repeat(pass, Size).ToArray());
            buffers.Flush();
        }

        Assert.Equal(1, staging.Made);
        Assert.Equal(StagingPool.Smallest, staging.Kept);
        buffers.Destroy(buffer);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void The_staging_pool_hands_back_a_returned_block_of_the_same_size_and_frees_what_it_cannot_keep()
    {
        using var pool = new StagingPool(gpu.Context);

        var small = pool.Take(100);
        small.Dispose();
        var again = pool.Take(StagingPool.Smallest);
        var bigger = pool.Take(StagingPool.Smallest + 1);
        var huge = pool.Take(StagingPool.Largest + 4);
        huge.Dispose();

        Assert.Same(small, again);
        Assert.Equal(2 * StagingPool.Smallest, bigger.Size);
        Assert.Equal(StagingPool.Largest + 4, huge.Size);
        Assert.Equal(0ul, pool.Kept);
        again.Dispose();
        bigger.Dispose();
        Assert.Equal(3 * StagingPool.Smallest, pool.Kept);
        Assert.Equal(3, pool.Made);
    }

    [Fact]
    public void Staging_blocks_a_burst_of_writes_left_are_freed_and_the_ones_still_in_use_are_kept()
    {
        int errors = gpu.ValidationErrors;
        using var pool = new StagingPool(gpu.Context);
        var burst = Enumerable.Range(0, 20).Select(_ => pool.Take(1 << 20)).ToArray();
        foreach (var block in burst)
        {
            block.Dispose();
        }

        // The first trims only learn how many blocks wait; those that wait through all of the next are freed, a few a trim.
        ulong kept = pool.Kept;
        for (int trim = 0; trim < 2 * StagingPool.TrimsKept + 10; trim++)
        {
            Assert.True(trim >= 2 * StagingPool.TrimsKept || pool.Kept == 20ul << 20);
            Assert.InRange(kept - pool.Kept, 0ul, (ulong)StagingPool.FreedAtOnce << 20);
            kept = pool.Kept;
            var (first, second) = (pool.Take(1 << 20), pool.Take(1 << 20));
            first.Dispose();
            second.Dispose();
            pool.Trim();
        }

        Assert.Equal(2ul << 20, pool.Kept);
        for (int trim = 0; trim < 2 * StagingPool.TrimsKept; trim++)
        {
            pool.Trim();
        }

        Assert.Equal(0ul, pool.Kept);
        Assert.Equal(20, pool.Made);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void Recording_trims_the_staging_pool_even_with_nothing_to_write()
    {
        var staging = new StagingPool(gpu.Context);
        using var buffers = new VulkanBuffers(gpu.Context, new IdTable<AdoptedBuffer>(), staging);
        staging.Take(Size).Dispose();

        for (int recording = 0; recording < 2 * StagingPool.TrimsKept; recording++)
        {
            buffers.Record(default, []);
        }

        Assert.Equal(0ul, staging.Kept);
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

    [Fact]
    public void A_mapped_buffer_reads_back_as_the_bytes_marked()
    {
        int errors = gpu.ValidationErrors;
        using var device = new VulkanGpu(gpu.Context);
        var buffer = device.CreateBuffer(new BufferDescription(Size, Mapped));
        byte[] first = Pattern(Size);
        byte[] second = [.. first.Reverse()];

        first.CopyTo(device.Mapped(buffer));
        device.MarkWritten(buffer, 0, Size);
        device.Bridge.FlushWrites();
        Assert.Equal(first, Read(device, buffer));

        second.CopyTo(device.Mapped(buffer));
        device.MarkWritten(buffer, 0, Size);
        device.Bridge.FlushWrites();
        Assert.Equal(second, Read(device, buffer));
        device.Destroy(buffer);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void Bytes_not_marked_do_not_reach_the_gpu_while_validation_is_on()
    {
        using var device = new VulkanGpu(gpu.Context);
        var buffer = device.CreateBuffer(new BufferDescription(Size, Mapped));
        device.Mapped(buffer).Clear();
        device.MarkWritten(buffer, 0, Size);
        device.Bridge.FlushWrites();

        byte[] pattern = Pattern(Size);
        pattern.CopyTo(device.Mapped(buffer));
        device.MarkWritten(buffer, 16, 16);
        device.Bridge.FlushWrites();

        byte[] bytes = Read(device, buffer);
        Assert.Equal(new byte[16], bytes[..16]);
        Assert.Equal(pattern[16..32], bytes[16..32]);
        Assert.Equal(new byte[Size - 32], bytes[32..]);
        device.Destroy(buffer);
    }

    [Fact]
    public void Words_marked_one_at_a_time_in_two_buffers_in_turn_reach_the_gpu_and_the_gaps_do_not()
    {
        using var device = new VulkanGpu(gpu.Context);
        var first = device.CreateBuffer(new BufferDescription(Size, Mapped));
        var second = device.CreateBuffer(new BufferDescription(Size, Mapped));
        device.Mapped(first).Clear();
        device.Mapped(second).Clear();
        device.MarkWritten(first, 0, Size);
        device.MarkWritten(second, 0, Size);
        device.Bridge.FlushWrites();

        byte[] pattern = Pattern(Size);
        pattern.CopyTo(device.Mapped(first));
        pattern.CopyTo(device.Mapped(second));
        for (int word = 0; word < Size / 4; word++)
        {
            // The first buffer skips its sixth word, the second its tenth: neither may reach the GPU.
            if (word != 5)
            {
                device.MarkWritten(first, word * 4, 4);
            }

            if (word != 9)
            {
                device.MarkWritten(second, word * 4, 4);
            }
        }

        device.Bridge.FlushWrites();
        Assert.Equal(WithGap(pattern, 5), Read(device, first));
        Assert.Equal(WithGap(pattern, 9), Read(device, second));
        device.Destroy(first);
        device.Destroy(second);
    }

    // The pattern with one word left as zero.
    private static byte[] WithGap(byte[] pattern, int word)
    {
        byte[] expected = [.. pattern];
        Array.Clear(expected, word * 4, 4);
        return expected;
    }

    [Fact]
    public void Destroying_a_mapped_buffer_drops_what_was_marked()
    {
        int errors = gpu.ValidationErrors;
        using var device = new VulkanGpu(gpu.Context);
        var buffer = device.CreateBuffer(new BufferDescription(Size, Mapped));
        device.MarkWritten(buffer, 0, Size);

        device.Destroy(buffer);
        device.Bridge.FlushWrites();

        var error = Assert.Throws<ArgumentException>(() => device.Mapped(buffer));
        Assert.Equal("A buffer is mapped only when it is made with BufferUsage.CpuWrites. (Parameter 'buffer')", error.Message);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void Marking_bytes_past_the_end_throws()
    {
        using var device = new VulkanGpu(gpu.Context);
        var buffer = device.CreateBuffer(new BufferDescription(Size, Mapped));

        var error = Assert.Throws<ArgumentException>(() => device.MarkWritten(buffer, 48, 32));

        Assert.Equal("32 bytes at 48 run past the end of a buffer of 64. (Parameter 'length')", error.Message);
        device.Destroy(buffer);
    }

    [Fact]
    public void Marking_bytes_not_in_whole_words_throws()
    {
        using var device = new VulkanGpu(gpu.Context);
        var buffer = device.CreateBuffer(new BufferDescription(Size, Mapped));

        var error = Assert.Throws<ArgumentException>(() => device.MarkWritten(buffer, 0, 6));

        Assert.Equal(
            "Written bytes are marked in whole 4-byte words, as WebGPU writes them, but 6 bytes at 0 were given. (Parameter 'offset')", error.Message);
        device.Destroy(buffer);
    }

    [Fact]
    public void Mapping_a_buffer_not_made_for_cpu_writes_throws()
    {
        using var device = new VulkanGpu(gpu.Context);
        var buffer = device.CreateBuffer(new BufferDescription(Size, Written));

        var error = Assert.Throws<ArgumentException>(() => device.MarkWritten(buffer, 0, Size));

        Assert.Equal("A buffer is mapped only when it is made with BufferUsage.CpuWrites. (Parameter 'buffer')", error.Message);
        device.Destroy(buffer);
    }

    [Fact]
    public void A_buffer_written_in_place_and_copied_into_throws()
    {
        using var device = new VulkanGpu(gpu.Context);

        var error = Assert.Throws<ArgumentException>(
            () => device.CreateBuffer(new BufferDescription(Size, BufferUsage.CpuWrites | BufferUsage.CopyDestination)));

        Assert.Equal(
            "A buffer the CPU writes in place is not also copied into: make it with BufferUsage.CpuWrites or BufferUsage.CopyDestination. (Parameter 'description')",
            error.Message);
    }

    private const BufferUsage Mapped = BufferUsage.CpuWrites | BufferUsage.CopySource;

    private static byte[] Pattern(int size) => [.. Enumerable.Range(0, size).Select(i => (byte)(i * 3 + 1))];

    // Copies the buffer through the layer into one the CPU reads.
    private unsafe byte[] Read(VulkanGpu device, BufferId buffer)
    {
        using var readback = GpuBuffer.CreateHostVisible(gpu.Context, Size, BufferUsageFlags.TransferDstBit);
        var into = device.Bridge.Adopt(readback.Handle, Size);
        var commands = new CommandList();
        commands.Copy(buffer, 0, into, 0, Size);
        gpu.Context.SubmitAndWait(cmd => device.Bridge.Play(commands, cmd));
        device.Bridge.Release(into);
        return new ReadOnlySpan<byte>(readback.Mapped, Size).ToArray();
    }
}
