using System.Runtime.InteropServices;
using Rendition.Vulkan;

namespace Rendition.Gpu.Vulkan;

/// <summary>
/// The buffers made with <see cref="BufferUsage.CpuWrites"/>, which the CPU writes in place. Without
/// <paramref name="copied"/> the CPU writes the mapping itself, as it always did on Vulkan. With it, as when validation
/// is on, the CPU writes a copy of its own and only the bytes marked with <see cref="Mark"/> reach the mapping when the
/// frame's writes are recorded, as on the web, where the marked bytes go with <c>queue.writeBuffer</c>. A writer that
/// forgets to mark what it wrote then shows it on the desktop too.
/// </summary>
internal sealed unsafe class VulkanMapped(bool copied) : IDisposable
{
    private readonly record struct Entry(GpuBuffer Buffer, nint Copy);

    private readonly Dictionary<int, Entry> _entries = [];
    private readonly MarkedRanges _marked = new();

    /// <summary>Takes in a buffer the layer made in host-visible memory for <paramref name="id"/>.</summary>
    public void Add(int id, GpuBuffer buffer)
    {
        nint copy = copied ? (nint)NativeMemory.AllocZeroed((nuint)buffer.Size) : 0;
        _entries[id] = new Entry(buffer, copy);
    }

    /// <inheritdoc cref="GpuDevice.Mapped"/>
    public Span<byte> Span(BufferId buffer)
    {
        var entry = EntryOf(buffer);
        return new Span<byte>(entry.Copy != 0 ? (void*)entry.Copy : entry.Buffer.Mapped, checked((int)entry.Buffer.Size));
    }

    /// <inheritdoc cref="GpuDevice.MarkWritten"/>
    public void Mark(BufferId buffer, long offset, long length)
    {
        var entry = EntryOf(buffer);
        if (offset % 4 != 0 || length % 4 != 0)
        {
            throw new ArgumentException(
                $"Written bytes are marked in whole 4-byte words, as WebGPU writes them, but {length} bytes at {offset} were given.", nameof(offset));
        }

        if (offset < 0 || length < 0 || offset + length > (long)entry.Buffer.Size)
        {
            throw new ArgumentException($"{length} bytes at {offset} run past the end of a buffer of {entry.Buffer.Size}.", nameof(length));
        }

        if (copied)
        {
            _marked.Add(buffer.Value, offset, length);
        }
    }

    /// <summary>Copies the marked bytes into the mappings, ahead of the submit that reads them.</summary>
    public void Send()
    {
        foreach (var (id, offset, length) in _marked.Ranges)
        {
            var entry = _entries[id];
            new ReadOnlySpan<byte>((byte*)entry.Copy + offset, (int)length)
                .CopyTo(new Span<byte>((byte*)entry.Buffer.Mapped + offset, (int)length));
        }

        _marked.Clear();
    }

    /// <summary>Forgets <paramref name="id"/>, and what was marked in it. Its buffer stays the caller's to dispose.</summary>
    public void Remove(int id)
    {
        if (_entries.Remove(id, out var entry) && entry.Copy != 0)
        {
            NativeMemory.Free((void*)entry.Copy);
        }

        _marked.Remove(id);
    }

    public void Dispose()
    {
        foreach (int id in _entries.Keys.ToArray())
        {
            Remove(id);
        }
    }

    private Entry EntryOf(BufferId buffer) =>
        _entries.TryGetValue(buffer.Value, out var entry)
            ? entry
            : throw new ArgumentException("A buffer is mapped only when it is made with BufferUsage.CpuWrites.", nameof(buffer));
}
