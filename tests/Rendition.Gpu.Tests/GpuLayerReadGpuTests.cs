using System.Runtime.InteropServices;
using Rendition.Gpu.Vulkan;
using Rendition.Passes;
using Rendition.Vulkan;
using Silk.NET.Vulkan;

namespace Rendition.Gpu.Tests;

/// <summary>Buffers read back with <see cref="GpuDevice.Read(BufferId, Span{byte})"/>, which ends once the frame it was asked for in has run.</summary>
[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class GpuLayerReadGpuTests(GpuFixture gpu) : IDisposable
{
    private const int Size = 64;
    private const BufferUsage Read = BufferUsage.CpuReads | BufferUsage.CopyDestination;
    private const BufferUsage Source = BufferUsage.CopyDestination | BufferUsage.CopySource;

    private readonly byte[] _bytes = new byte[Size];
    private readonly VulkanGpu _device = new(gpu.Context);

    public void Dispose() => _device.Dispose();

    [Fact]
    public void A_copied_buffer_reads_back_once_its_frame_is_done()
    {
        int errors = gpu.ValidationErrors;
        var read = Copied(_device);
        using var fence = new TestFence(gpu.Context, signalled: false);

        Assert.False(_device.Read(read, _bytes));
        _device.Bridge.Submitted(slot: 1, fence.Handle);
        _device.Bridge.Finished(slot: 1);

        Assert.True(_device.Read(read, _bytes));
        Assert.Equal(Pattern(Size), _bytes);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_read_is_not_there_before_its_frame_has_run()
    {
        var read = Copied(_device);
        using var fence = new TestFence(gpu.Context, signalled: false);

        Assert.False(_device.Read(read, _bytes));
        // Another slot's frame finishing says nothing about this one.
        _device.Bridge.Finished(slot: 0);
        Assert.False(_device.Read(read, _bytes));
        _device.Bridge.Submitted(slot: 1, fence.Handle);
        _device.Bridge.Finished(slot: 0);
        Assert.False(_device.Read(read, _bytes));

        _device.Bridge.Finished(slot: 1);
        Assert.True(_device.Read(read, _bytes));
        // The read has ended, so the next call asks again.
        Assert.False(_device.Read(read, _bytes));
    }

    [Fact]
    public void A_read_is_there_once_its_frames_fence_is_signalled_before_its_slot_comes_round()
    {
        var read = Copied(_device);
        using var fence = new TestFence(gpu.Context, signalled: true);

        Assert.False(_device.Read(read, _bytes));
        _device.Bridge.Submitted(slot: 1, fence.Handle);

        Assert.True(_device.Read(read, _bytes));
        Assert.Equal(Pattern(Size), _bytes);
    }

    [Fact]
    public void A_read_asked_for_outside_a_frame_ends_with_FinishReads()
    {
        var read = Copied(_device);
        var bytes = new byte[16];

        Assert.False(_device.Read(read, bytes));
        _device.Bridge.FinishReads();

        Assert.True(_device.Read(read, bytes));
        Assert.Equal(Pattern(Size)[..16], bytes);
    }

    [Fact]
    public void Copying_into_a_buffer_being_read_throws()
    {
        var (source, read) = Filled(_device);
        using var fence = new TestFence(gpu.Context, signalled: false);
        Assert.False(_device.Read(read, new byte[Size]));
        _device.Bridge.Submitted(slot: 0, fence.Handle);

        var thrown = Assert.Throws<InvalidOperationException>(() => Check(_device, list => list.Copy(source, 0, read, 0, Size)));
        Assert.Equal($"Buffer {read.Value} is being read; copy into it again once Read has returned true.", thrown.Message);
    }

    [Fact]
    public void Copying_into_a_buffer_in_the_frame_its_read_was_asked_for_is_fine()
    {
        var (source, read) = Filled(_device);
        Assert.False(_device.Read(read, _bytes));

        Play(_device, list => list.Copy(source, 0, read, 0, Size));
        _device.Bridge.FinishReads();

        Assert.True(_device.Read(read, _bytes));
        Assert.Equal(Pattern(Size), _bytes);
    }

    [Fact]
    public void Reading_a_buffer_not_made_for_cpu_reads_throws()
    {
        var buffer = _device.CreateBuffer(new BufferDescription(Size, Source));

        var thrown = Assert.Throws<ArgumentException>(() => _device.Read(buffer, new byte[Size]));
        Assert.StartsWith("A buffer is read back only when it is made with BufferUsage.CpuReads.", thrown.Message);
    }

    [Fact]
    public void Reading_more_bytes_than_the_buffer_holds_throws()
    {
        var buffer = _device.CreateBuffer(new BufferDescription(Size, Read));

        var thrown = Assert.Throws<ArgumentException>(() => _device.Read(buffer, new byte[Size + 4]));
        Assert.StartsWith($"{Size + 4} bytes were asked for from a buffer of {Size}.", thrown.Message);
    }

    [Fact]
    public void A_buffer_the_cpu_reads_but_nothing_copies_into_throws()
    {

        var thrown = Assert.Throws<ArgumentException>(() => _device.CreateBuffer(new BufferDescription(Size, BufferUsage.CpuReads | BufferUsage.Storage)));
        Assert.StartsWith("A buffer the CPU reads is made with BufferUsage.CpuReads | BufferUsage.CopyDestination and nothing else", thrown.Message);
    }

    [Fact]
    public void A_texture_copy_reads_back_its_texels_a_row_every_bytes_per_row()
    {
        int errors = gpu.ValidationErrors;
        // Two 4 x 4 layers, each texel's four bytes its x, y, layer and 9.
        var texture = _device.CreateTexture(new TextureDescription(4, 4, GpuFormat.Rgba8Unorm, TextureUsage.CopyDestination | TextureUsage.CopySource) { Layers = 2 });
        for (int layer = 0; layer < 2; layer++)
        {
            _device.WriteTexture(texture, new TextureWrite(Layer: layer), Texels(layer));
        }

        _device.Bridge.FlushWrites();
        var read = _device.CreateBuffer(new BufferDescription(256 * 2 * 2, Read));

        Play(_device, list => list.Copy(new TextureCopy(texture, Mip: 0, X: 1, Y: 2, Width: 2, Height: 2, FirstLayer: 0, Layers: 2), read, 0, 256));
        var bytes = new byte[256 * 2 * 2];
        Assert.False(_device.Read(read, bytes));
        _device.Bridge.FinishReads();
        Assert.True(_device.Read(read, bytes));

        for (int layer = 0; layer < 2; layer++)
        {
            for (int row = 0; row < 2; row++)
            {
                int at = (layer * 2 + row) * 256;
                Assert.Equal(new byte[] { 1, (byte)(2 + row), (byte)layer, 9, 2, (byte)(2 + row), (byte)layer, 9 }, bytes[at..(at + 8)]);
            }
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_texture_to_texture_copy_moves_the_picked_texels_to_the_place_given()
    {
        int errors = gpu.ValidationErrors;
        var source = _device.CreateTexture(new TextureDescription(4, 4, GpuFormat.Rgba8Unorm, TextureUsage.CopyDestination | TextureUsage.CopySource) { Layers = 2 });
        for (int layer = 0; layer < 2; layer++)
        {
            _device.WriteTexture(source, new TextureWrite(Layer: layer), Texels(layer));
        }

        // It rests ready to sample between copies, as a held picture does.
        var destination = _device.CreateTexture(new TextureDescription(4, 4, GpuFormat.Rgba8Unorm, TextureUsage.CopyDestination | TextureUsage.CopySource));
        _device.Bridge.FlushWrites();
        var read = _device.CreateBuffer(new BufferDescription(256 * 2, Read));

        Play(_device, list =>
        {
            list.Copy(
                new TextureCopy(source, Mip: 0, X: 1, Y: 2, Width: 2, Height: 2, FirstLayer: 1, Layers: 1),
                new TextureCopy(destination, Mip: 0, X: 2, Y: 0, Width: 2, Height: 2, FirstLayer: 0, Layers: 1));
            list.Copy(new TextureCopy(destination, Mip: 0, X: 2, Y: 0, Width: 2, Height: 2, FirstLayer: 0, Layers: 1), read, 0, 256);
        });
        var bytes = new byte[256 * 2];
        Assert.False(_device.Read(read, bytes));
        _device.Bridge.FinishReads();
        Assert.True(_device.Read(read, bytes));

        for (int row = 0; row < 2; row++)
        {
            int at = row * 256;
            Assert.Equal(new byte[] { 1, (byte)(2 + row), 1, 9, 2, (byte)(2 + row), 1, 9 }, bytes[at..(at + 8)]);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    /// <summary>
    /// A texture that is drawn to and written by compute rests ready to sample, as an environment cube does, so the
    /// layer moves the mip a dispatch writes to General and back, keeping the mip below as it was.
    /// </summary>
    [Fact]
    public void A_compute_pass_writes_one_mip_of_a_texture_resting_ready_to_sample()
    {
        int errors = gpu.ValidationErrors;
        var texture = _device.CreateTexture(new TextureDescription(4, 4, GpuFormat.Rgba8Unorm,
            TextureUsage.RenderTarget | TextureUsage.Storage | TextureUsage.CopySource) { Mips = 2 });
        var mip = _device.CreateView(texture, new ViewDescription(BaseMip: 1, Mips: 1));
        using var fill = new ComputePass(_device, "test_fill.comp");
        var group = _device.CreateBindGroup(fill.Pipeline, 0, [Bind.StorageImage("outputImage", mip)]);
        var read = _device.CreateBuffer(new BufferDescription(256 * 2, Read));

        Play(_device, list =>
        {
            fill.Record(list, [group], MemoryMarshal.AsBytes<float>([1f / 255f, 9f / 255f]), (1, 1, 1));
            list.Copy(new TextureCopy(texture, Mip: 1, X: 0, Y: 0, Width: 2, Height: 2, FirstLayer: 0, Layers: 1), read, 0, 256);
        });
        var bytes = new byte[256 * 2];
        Assert.False(_device.Read(read, bytes));
        _device.Bridge.FinishReads();
        Assert.True(_device.Read(read, bytes));

        for (int row = 0; row < 2; row++)
        {
            int at = row * 256;
            Assert.Equal(new byte[] { 0, (byte)row, 9, 255, 1, (byte)row, 9, 255 }, bytes[at..(at + 8)]);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_texture_to_texture_copy_of_two_sizes_throws()
    {
        var list = new CommandList();

        var thrown = Assert.Throws<ArgumentException>(() => list.Copy(
            new TextureCopy(new TextureId(1), Mip: 0, X: 0, Y: 0, Width: 2, Height: 2, FirstLayer: 0, Layers: 1),
            new TextureCopy(new TextureId(2), Mip: 0, X: 0, Y: 0, Width: 2, Height: 1, FirstLayer: 0, Layers: 1)));
        Assert.Equal("A texture copy moves the same size it takes, as WebGPU's does: 2 by 2 by 1 into 2 by 1 by 1. (Parameter 'destination')", thrown.Message);
    }

    [Fact]
    public void A_texture_copy_of_more_than_one_row_whose_rows_are_not_256_bytes_apart_throws()
    {
        var list = new CommandList();

        var thrown = Assert.Throws<ArgumentException>(() =>
            list.Copy(new TextureCopy(new TextureId(1), Mip: 0, X: 0, Y: 0, Width: 2, Height: 2, FirstLayer: 0, Layers: 1), new BufferId(2), 0, 16));
        Assert.StartsWith("A copy of more than one row puts its rows a multiple of 256 bytes apart, as WebGPU asks, not 16.", thrown.Message);
    }

    [Fact]
    public void A_texture_copy_whose_rows_do_not_fit_bytes_per_row_throws()
    {
        var texture = _device.CreateTexture(new TextureDescription(128, 1, GpuFormat.Rgba8Unorm, TextureUsage.CopySource));
        var read = _device.CreateBuffer(new BufferDescription(1024, Read));

        var thrown = Assert.Throws<ArgumentException>(() =>
            Check(_device, list => list.Copy(new TextureCopy(texture, Mip: 0, X: 0, Y: 0, Width: 128, Height: 1, FirstLayer: 0, Layers: 1), read, 0, 256)));
        Assert.StartsWith("A row of 128 texels of Rgba8Unorm takes 512 bytes, more than the 256 a row is given.", thrown.Message);
    }

    // A buffer the CPU reads, with the pattern copied into it.
    private BufferId Copied(VulkanGpu _device)
    {
        var (source, read) = Filled(_device);
        Play(_device, list => list.Copy(source, 0, read, 0, Size));
        return read;
    }

    // A buffer holding the pattern, and one the CPU reads that it can be copied into.
    private static (BufferId Source, BufferId Read) Filled(VulkanGpu _device)
    {
        var source = _device.CreateBuffer(new BufferDescription(Size, Source));
        _device.WriteBuffer(source, 0, Pattern(Size));
        _device.Bridge.FlushWrites();
        return (source, _device.CreateBuffer(new BufferDescription(Size, Read)));
    }

    private void Play(VulkanGpu _device, Action<CommandList> record)
    {
        var list = new CommandList();
        record(list);
        gpu.Context.SubmitAndWait(cmd => _device.Bridge.Play(list, cmd));
    }

    // Plays a list that throws before it records anything, so no command buffer is left half recorded.
    private static void Check(VulkanGpu _device, Action<CommandList> record)
    {
        var list = new CommandList();
        record(list);
        _device.Bridge.Play(list, default);
    }

    private static byte[] Texels(int layer)
    {
        var bytes = new byte[4 * 4 * 4];
        for (int y = 0; y < 4; y++)
        {
            for (int x = 0; x < 4; x++)
            {
                int at = (y * 4 + x) * 4;
                (bytes[at], bytes[at + 1], bytes[at + 2], bytes[at + 3]) = ((byte)x, (byte)y, (byte)layer, 9);
            }
        }

        return bytes;
    }

    private static byte[] Pattern(int size) => [.. Enumerable.Range(0, size).Select(i => (byte)(i * 3 + 1))];

    // A fence standing for a frame's, signalled or never.
    private sealed unsafe class TestFence : IDisposable
    {
        private readonly VulkanContext _context;

        public Fence Handle { get; }

        public TestFence(VulkanContext context, bool signalled)
        {
            _context = context;
            var info = new FenceCreateInfo
            {
                SType = StructureType.FenceCreateInfo,
                Flags = signalled ? FenceCreateFlags.SignaledBit : FenceCreateFlags.None,
            };
            context.Api.CreateFence(context.Device, &info, null, out var fence).Check();
            Handle = fence;
        }

        public void Dispose() => _context.Api.DestroyFence(_context.Device, Handle, null);
    }
}
