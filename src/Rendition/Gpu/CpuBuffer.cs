using System.Runtime.InteropServices;

namespace Rendition.Gpu;

/// <summary>
/// A buffer made with <see cref="BufferUsage.CpuWrites"/>, held with the device that made it, so a writer writes it and
/// marks what it wrote in one place: only marked bytes are sure to reach the GPU.
/// </summary>
internal readonly unsafe struct CpuBuffer
{
    private readonly GpuDevice _gpu;

    private CpuBuffer(GpuDevice gpu, BufferId id, long size)
    {
        _gpu = gpu;
        Id = id;
        Size = size;
    }

    /// <summary>A buffer of <paramref name="size"/> bytes the CPU writes in place, used as <paramref name="usage"/> also says.</summary>
    public static CpuBuffer Create(GpuDevice gpu, long size, BufferUsage usage) =>
        new(gpu, gpu.CreateBuffer(new BufferDescription(size, usage | BufferUsage.CpuWrites)), size);

    public BufferId Id { get; }

    public long Size { get; }

    /// <summary>Writes <paramref name="items"/> from byte <paramref name="offset"/>, and marks them written.</summary>
    public void Write<T>(long offset, ReadOnlySpan<T> items) where T : unmanaged
    {
        var bytes = MemoryMarshal.AsBytes(items);
        bytes.CopyTo(_gpu.Mapped(Id)[(int)offset..]);
        Mark(offset, bytes.Length);
    }

    /// <summary>Writes one <paramref name="item"/> at the start, and marks it written.</summary>
    public void Write<T>(in T item) where T : unmanaged => Write(0, new ReadOnlySpan<T>(in item));

    /// <summary>
    /// <paramref name="count"/> items from byte <paramref name="offset"/>, for a writer that fills them in place. Mark
    /// what it filled with <see cref="Mark"/>.
    /// </summary>
    public Span<T> Items<T>(long offset, int count) where T : unmanaged =>
        MemoryMarshal.Cast<byte, T>(_gpu.Mapped(Id)[(int)offset..])[..count];

    /// <summary>
    /// Marks <paramref name="length"/> bytes from <paramref name="offset"/> as written. A word written only in part
    /// goes whole, so the offset is a whole word and the length is rounded up to one.
    /// </summary>
    public void Mark(long offset, long length) => _gpu.MarkWritten(Id, offset, (length + 3) & ~3L);

    public void Dispose() => _gpu.Destroy(Id);
}
