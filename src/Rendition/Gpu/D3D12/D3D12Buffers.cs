using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// A buffer the layer made. One the GPU uses lives in its own memory and rests in the common state, from which a copy
/// moves it without a barrier; one the CPU writes or reads lives in an upload or readback heap, which never changes
/// state, and stays mapped for its whole life.
/// </summary>
internal sealed unsafe class D3D12Buffer(ComPtr<ID3D12Resource> resource, in BufferDescription description, byte* mapped)
{
    public ComPtr<ID3D12Resource> Resource { get; } = resource;

    public BufferDescription Description { get; } = description;

    /// <summary>Where the CPU reads or writes it, or null for one only the GPU uses.</summary>
    public byte* Mapped { get; } = mapped;

    /// <summary>Whether it is in an upload or readback heap, whose state is fixed.</summary>
    public bool Fixed => Mapped is not null;
}

/// <summary>
/// The buffers the layer made, the reads asked of them and the CPU's writes in place. See "Direct3D 12" in
/// docs/design/gpu-layer.md.
/// </summary>
internal sealed unsafe class D3D12Buffers(ComPtr<ID3D12Device> device, D3D12Fence fence, bool copied) : IDisposable
{
    /// <summary>A uniform buffer's views cover whole 256-byte blocks, so its size is rounded up to one.</summary>
    private const long UniformAlignment = 256;

    public IdTable<D3D12Buffer> Table { get; } = new();

    /// <inheritdoc cref="MappedBuffers"/>
    public MappedBuffers Mapped { get; } = new(copied);

    /// <summary>The reads asked for and not yet taken, each ended by the fence value of the submit that copied into it.</summary>
    public BufferReads<ulong> Reads { get; } = new(fence.Done);

    /// <inheritdoc cref="GpuDevice.CreateBuffer"/>
    public BufferId Create(in BufferDescription description)
    {
        BufferRules.CheckMade(description);
        var usage = description.Usage;
        var (heap, state) = usage.HasFlag(BufferUsage.CpuWrites) ? (HeapType.Upload, ResourceStates.GenericRead)
            : usage.HasFlag(BufferUsage.CpuReads) ? (HeapType.Readback, ResourceStates.CopyDest)
            : (HeapType.Default, ResourceStates.Common);
        long size = usage.HasFlag(BufferUsage.Uniform) ? Align(description.Size, UniformAlignment) : description.Size;
        // An upload or readback heap can't hold one shaders write, so a storage buffer the CPU writes is only read.
        var flags = usage.HasFlag(BufferUsage.Storage) && heap == HeapType.Default ? ResourceFlags.AllowUnorderedAccess : ResourceFlags.None;
        var resource = Make(device, heap, size, state, flags);
        byte* mapped = null;
        if (heap != HeapType.Default)
        {
            // The CPU reads all of a readback buffer, and reads nothing of an upload one.
            var read = new Silk.NET.Direct3D12.Range(0, heap == HeapType.Readback ? (nuint)size : 0);
            D3D12Errors.Check(resource.Map(0, &read, (void**)&mapped), "map a buffer");
        }

        int id = Table.Add(new D3D12Buffer(resource, description, mapped));
        if (heap == HeapType.Upload)
        {
            Mapped.Add(id, mapped, description.Size);
        }

        return new BufferId(id);
    }

    /// <inheritdoc cref="GpuDevice.Read(BufferId, Span{byte})"/>
    public bool Read(BufferId id, Span<byte> bytes)
    {
        var buffer = Table[id.Value];
        BufferRules.CheckRead(buffer.Description.Usage, buffer.Description.Size, bytes.Length);
        if (!Reads.Take(id.Value))
        {
            return false;
        }

        new ReadOnlySpan<byte>(buffer.Mapped, bytes.Length).CopyTo(bytes);
        return true;
    }

    /// <summary>Releases the buffer at once, and forgets its read and what was marked in it.</summary>
    public void Destroy(BufferId id)
    {
        var buffer = Table[id.Value];
        Table.Remove(id.Value);
        Reads.Remove(id.Value);
        Mapped.Remove(id.Value);
        buffer.Resource.Dispose();
    }

    public void Dispose()
    {
        Mapped.Dispose();
        foreach (var buffer in Table.Items)
        {
            buffer.Resource.Dispose();
        }
    }

    /// <summary>A committed buffer of <paramref name="size"/> bytes in <paramref name="heap"/>, starting in <paramref name="state"/>.</summary>
    public static ComPtr<ID3D12Resource> Make(ComPtr<ID3D12Device> device, HeapType heap, long size, ResourceStates state,
        ResourceFlags flags = ResourceFlags.None)
    {
        var properties = new HeapProperties { Type = heap };
        var desc = new ResourceDesc
        {
            Dimension = ResourceDimension.Buffer,
            Width = (ulong)Math.Max(size, 1),
            Height = 1,
            DepthOrArraySize = 1,
            MipLevels = 1,
            SampleDesc = new Silk.NET.DXGI.SampleDesc(1, 0),
            Layout = TextureLayout.LayoutRowMajor,
            Flags = flags,
        };
        D3D12Errors.Check(device.CreateCommittedResource(&properties, HeapFlags.None, &desc, state, null,
            out ComPtr<ID3D12Resource> buffer), "make a buffer");
        return buffer;
    }

    /// <summary><paramref name="value"/> rounded up to a multiple of <paramref name="alignment"/>.</summary>
    public static long Align(long value, long alignment) => (value + alignment - 1) / alignment * alignment;
}
