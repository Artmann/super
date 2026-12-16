using System.Numerics;
using Rendition.Gpu.D3D12;
using Rendition.Gpu.Vulkan;

namespace Rendition.Gpu.Tests;

/// <summary>
/// What every backend's resources do the same: buffers and textures written, copied and read back, and timestamps.
/// Each test runs once on Vulkan and, on Windows, once on Direct3D 12, through <see cref="BackendDevice"/>.
/// </summary>
[Collection(DebugLayerCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class GpuLayerBackendGpuTests(GpuFixture gpu)
{
    // 13 texels of four bytes is 52 bytes a row, so a backend that copies rows 256 bytes apart has to pad them.
    private const int OddWidth = 13;
    private const int OddHeight = 5;
    private const int RowPitch = 256;

    /// <summary>Vulkan everywhere, and Direct3D 12 where there is one.</summary>
    public static TheoryData<GpuBackend> Backends => OperatingSystem.IsWindows()
        ? new TheoryData<GpuBackend> { GpuBackend.Vulkan, GpuBackend.Direct3D12 }
        : new TheoryData<GpuBackend> { GpuBackend.Vulkan };

    [Theory]
    [MemberData(nameof(Backends))]
    public void Two_writes_into_a_buffer_land_in_order_and_read_back(GpuBackend backend)
    {
        using var opened = BackendDevice.Open(backend, gpu);
        var device = opened.Device;
        int errors = device.Health.ValidationErrors;
        var (buffer, read) = BufferAndReader(device);
        byte[] whole = [.. Enumerable.Range(0, 64).Select(i => (byte)(i + 1))];
        byte[] middle = [.. Enumerable.Repeat((byte)200, 16)];

        device.WriteBuffer(buffer, 0, whole);
        device.WriteBuffer(buffer, 16, middle);
        byte[] bytes = ReadBack(device, read, 64, list => list.Copy(buffer, 0, read, 0, 64));

        byte[] expected = [.. whole];
        middle.CopyTo(expected, 16);
        Assert.Equal(expected, bytes);
        device.Destroy(buffer);
        device.Destroy(read);
        Assert.Equal(errors, device.Health.ValidationErrors);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void A_texture_with_an_odd_row_width_writes_and_reads_back(GpuBackend backend)
    {
        using var opened = BackendDevice.Open(backend, gpu);
        var device = opened.Device;
        int errors = device.Health.ValidationErrors;
        var texture = device.CreateTexture(new TextureDescription(OddWidth, OddHeight, GpuFormat.Rgba8Unorm,
            TextureUsage.CopySource | TextureUsage.CopyDestination));
        byte[] texels = Texels(OddWidth, OddHeight);

        device.WriteTexture(texture, default, texels);
        byte[] rows = ReadRows(device, new TextureCopy(texture, 0, 0, 0, OddWidth, OddHeight, 0, 1));

        for (int y = 0; y < OddHeight; y++)
        {
            Assert.Equal(texels.AsSpan(y * OddWidth * 4, OddWidth * 4).ToArray(), rows.AsSpan(y * RowPitch, OddWidth * 4).ToArray());
        }

        device.Destroy(texture);
        Assert.Equal(errors, device.Health.ValidationErrors);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void A_box_copied_from_one_texture_into_another_lands_where_asked(GpuBackend backend)
    {
        using var opened = BackendDevice.Open(backend, gpu);
        var device = opened.Device;
        int errors = device.Health.ValidationErrors;
        const TextureUsage Copied = TextureUsage.CopySource | TextureUsage.CopyDestination;
        var source = device.CreateTexture(new TextureDescription(OddWidth, OddHeight, GpuFormat.Rgba8Unorm, Copied));
        var target = device.CreateTexture(new TextureDescription(16, 8, GpuFormat.Rgba8Unorm, Copied));
        byte[] texels = Texels(OddWidth, OddHeight);
        device.WriteTexture(source, default, texels);
        device.WriteTexture(target, default, new byte[16 * 8 * 4]);

        // Eight by three texels from (2, 1) of the source, into (4, 2) of the target.
        device.Queue.SubmitNow(list => list.Copy(new TextureCopy(source, 0, 2, 1, 8, 3, 0, 1), new TextureCopy(target, 0, 4, 2, 8, 3, 0, 1)));
        byte[] rows = ReadRows(device, new TextureCopy(target, 0, 0, 0, 16, 8, 0, 1));

        for (int y = 0; y < 8; y++)
        {
            for (int x = 0; x < 16; x++)
            {
                bool copied = x >= 4 && x < 12 && y >= 2 && y < 5;
                byte[] expected = copied ? texels.AsSpan(((y - 1) * OddWidth + x - 2) * 4, 4).ToArray() : new byte[4];
                Assert.Equal(expected, rows.AsSpan(y * RowPitch + x * 4, 4).ToArray());
            }
        }

        device.Destroy(source);
        device.Destroy(target);
        Assert.Equal(errors, device.Health.ValidationErrors);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void Clearing_part_of_a_buffer_zeroes_only_that_part(GpuBackend backend)
    {
        using var opened = BackendDevice.Open(backend, gpu);
        var device = opened.Device;
        int errors = device.Health.ValidationErrors;
        var (buffer, read) = BufferAndReader(device);
        byte[] whole = [.. Enumerable.Repeat((byte)9, 64)];
        device.WriteBuffer(buffer, 0, whole);

        byte[] bytes = ReadBack(device, read, 64, list =>
        {
            list.ClearBuffer(buffer, 16, 32);
            list.Copy(buffer, 0, read, 0, 64);
        });

        byte[] expected = [.. whole];
        Array.Clear(expected, 16, 32);
        Assert.Equal(expected, bytes);
        device.Destroy(buffer);
        device.Destroy(read);
        Assert.Equal(errors, device.Health.ValidationErrors);
    }

    // The frame's lights and bones are storage buffers the CPU writes each frame, which Direct3D 12 can only keep in an
    // upload heap that shaders don't write.
    [Theory]
    [MemberData(nameof(Backends))]
    public void A_storage_buffer_the_cpu_writes_hands_on_the_bytes_marked(GpuBackend backend)
    {
        using var opened = BackendDevice.Open(backend, gpu);
        var device = opened.Device;
        int errors = device.Health.ValidationErrors;
        var buffer = device.CreateBuffer(new BufferDescription(64, BufferUsage.Storage | BufferUsage.CpuWrites | BufferUsage.CopySource));
        var read = device.CreateBuffer(new BufferDescription(64, BufferUsage.CpuReads | BufferUsage.CopyDestination));
        byte[] whole = [.. Enumerable.Range(0, 64).Select(i => (byte)(i * 3 + 1))];

        whole.CopyTo(device.Mapped(buffer));
        device.MarkWritten(buffer, 0, 64);
        byte[] bytes = ReadBack(device, read, 64, list => list.Copy(buffer, 0, read, 0, 64));

        Assert.Equal(whole, bytes);
        device.Destroy(buffer);
        device.Destroy(read);
        Assert.Equal(errors, device.Health.ValidationErrors);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void A_render_pass_that_clears_fills_its_target_with_the_colour(GpuBackend backend)
    {
        using var opened = BackendDevice.Open(backend, gpu);
        var device = opened.Device;
        int errors = device.Health.ValidationErrors;
        var texture = device.CreateTexture(new TextureDescription(OddWidth, OddHeight, GpuFormat.Rgba8Unorm,
            TextureUsage.RenderTarget | TextureUsage.CopySource));
        var view = device.CreateView(texture, default);

        device.Queue.SubmitNow(list =>
        {
            list.BeginRenderPass([new ColorTarget(view, LoadOp.Clear, new Vector4(1, 0, 0, 1))], null);
            list.EndPass();
        });
        byte[] rows = ReadRows(device, new TextureCopy(texture, 0, 0, 0, OddWidth, OddHeight, 0, 1));

        for (int y = 0; y < OddHeight; y++)
        {
            for (int x = 0; x < OddWidth; x++)
            {
                Assert.Equal(new byte[] { 255, 0, 0, 255 }, rows.AsSpan(y * RowPitch + x * 4, 4).ToArray());
            }
        }

        device.Destroy(texture);
        Assert.Equal(errors, device.Health.ValidationErrors);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void A_timestamp_written_later_reads_later(GpuBackend backend)
    {
        using var opened = BackendDevice.Open(backend, gpu);
        var device = opened.Device;
        int errors = device.Health.ValidationErrors;
        var set = device.CreateQuerySet(2);
        Assert.NotEqual(0, set.Value);
        var nanoseconds = new ulong[2];

        device.Queue.SubmitNow(list => list.WriteTimestamp(set, 0));
        Assert.False(device.Read(set, nanoseconds));
        device.Queue.SubmitNow(list => list.WriteTimestamp(set, 1));

        Assert.True(device.Read(set, nanoseconds));
        Assert.True(nanoseconds[1] > nanoseconds[0], $"{nanoseconds[1]} should be after {nanoseconds[0]}.");
        device.Destroy(set);
        Assert.Equal(errors, device.Health.ValidationErrors);
    }

    [Theory]
    [MemberData(nameof(Backends))]
    public void A_copy_past_a_buffers_end_counts_as_a_validation_message_and_a_valid_one_does_not(GpuBackend backend)
    {
        using var opened = BackendDevice.Open(backend, gpu);
        var device = opened.Device;
        var source = device.CreateBuffer(new BufferDescription(512, BufferUsage.CopySource | BufferUsage.CopyDestination));
        var target = device.CreateBuffer(new BufferDescription(256, BufferUsage.CopySource | BufferUsage.CopyDestination));
        int errors = device.Health.ValidationErrors;

        device.Queue.SubmitNow(list => list.Copy(source, 0, target, 0, 256));
        Assert.Equal(errors, device.Health.ValidationErrors);

        // Four bytes past the target's end. Direct3D 12's debug layer may also fail the list's Close, which throws;
        // what matters here is that the message was counted.
        Record.Exception(() => device.Queue.SubmitNow(list => list.Copy(source, 0, target, 0, 260)));
        Assert.True(device.Health.ValidationErrors > errors, $"{device.Health.ValidationErrors} messages, as before the bad copy.");
    }

    // A 64-byte buffer the GPU copies into and out of, and one as large the CPU reads it back through.
    private static (BufferId Buffer, BufferId Read) BufferAndReader(GpuDevice device) => (
        device.CreateBuffer(new BufferDescription(64, BufferUsage.CopySource | BufferUsage.CopyDestination)),
        device.CreateBuffer(new BufferDescription(64, BufferUsage.CpuReads | BufferUsage.CopyDestination)));

    private static byte[] Texels(int width, int height) => [.. Enumerable.Range(0, width * height * 4).Select(i => (byte)(i * 7 + 1))];

    // The rows of the box copy picks, RowPitch bytes apart, as a copy into a buffer lays them out.
    internal static byte[] ReadRows(GpuDevice device, in TextureCopy copy)
    {
        int size = RowPitch * copy.Height;
        var read = device.CreateBuffer(new BufferDescription(size, BufferUsage.CpuReads | BufferUsage.CopyDestination));
        var box = copy;
        byte[] rows = ReadBack(device, read, size, list => list.Copy(box, read, 0, RowPitch));
        device.Destroy(read);
        return rows;
    }

    // Asks for the read inside the work that copies into the buffer, as a frame does, then reads it once that's done.
    private static byte[] ReadBack(GpuDevice device, BufferId read, int size, Action<CommandList> copy)
    {
        var bytes = new byte[size];
        device.Queue.SubmitNow(list =>
        {
            copy(list);
            Assert.False(device.Read(read, bytes));
        });
        Assert.True(device.Read(read, bytes));
        return bytes;
    }
}

/// <summary>
/// A device of either backend for the GPU layer's tests, with validation on. Vulkan's shares the fixture's context;
/// Direct3D 12's has a hidden window of its own and runs on the fastest GPU, or on WARP, Windows' software device, when
/// <c>SUPER_TEST_WARP</c> is 1 or the machine has no GPU that can.
/// </summary>
internal sealed class BackendDevice : IDisposable
{
    private const int Size = 64;

    private readonly GlfwSurface? _window;
    private readonly IDisposable? _surface;

    private BackendDevice(GpuDevice device, GlfwSurface? window, IDisposable? surface)
    {
        Device = device;
        _window = window;
        _surface = surface;
    }

    public GpuDevice Device { get; }

    public static BackendDevice Open(GpuBackend backend, GpuFixture gpu)
    {
        if (backend == GpuBackend.Vulkan)
        {
            return new BackendDevice(new VulkanGpu(gpu.Context), null, null);
        }

        var window = new GlfwSurface(Size);
        try
        {
            var start = Start(window);
            return new BackendDevice(start.Device, window, start.Unclaimed);
        }
        catch
        {
            window.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        _surface?.Dispose();
        Device.Dispose();
        _window?.Dispose();
    }

    /// <summary>
    /// A Direct3D 12 start on <paramref name="window"/>, as <see cref="GpuStarter"/> hands the renderer, on WARP when
    /// <c>SUPER_TEST_WARP</c> is 1 or no GPU can. Its device and unclaimed surface are the caller's.
    /// </summary>
    public static GpuStart Start(GlfwSurface window)
    {
        bool warp = Environment.GetEnvironmentVariable("SUPER_TEST_WARP") == "1";
        try
        {
            return D3D12Start.Make(Options(window, warp), window.Surface.Win32Window);
        }
        catch (GpuStartException) when (!warp)
        {
            return D3D12Start.Make(Options(window, warp: true), window.Surface.Win32Window);
        }
    }

    private static RendererOptions Options(GlfwSurface window, bool warp) => new()
    {
        Surface = window.Surface, Width = Size, Height = Size, EnableValidation = true, UseWarp = warp,
    };
}
