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

    private readonly record struct Marked(int Id, long Offset, long Length);

    private readonly Dictionary<int, Entry> _entries = [];
    private readonly List<Marked> _marked = [];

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

        if (copied && length > 0 && !Extend(buffer.Value, offset, length))
        {
            _marked.Add(new Marked(buffer.Value, offset, length));
        }
    }

    // Grows one of the last few ranges marked in the buffer when the new one starts inside it or just after it, so a
    // writer that marks one item at a time, in a few buffers in turn, keeps a range for each rather than one per item.
    private bool Extend(int id, long offset, long length)
    {
        for (int i = _marked.Count - 1; i >= Math.Max(0, _marked.Count - 4); i--)
        {
            var last = _marked[i];
            if (last.Id == id && offset >= last.Offset && offset <= last.Offset + last.Length)
            {
                _marked[i] = last with { Length = Math.Max(last.Length, offset + length - last.Offset) };
                return true;
            }
        }

        return false;
    }

    /// <summary>Copies the marked bytes into the mappings, ahead of the submit that reads them.</summary>
    public void Send()
    {
        foreach (var marked in _marked)
        {
            var entry = _entries[marked.Id];
            new ReadOnlySpan<byte>((byte*)entry.Copy + marked.Offset, (int)marked.Length)
                .CopyTo(new Span<byte>((byte*)entry.Buffer.Mapped + marked.Offset, (int)marked.Length));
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

        _marked.RemoveAll(marked => marked.Id == id);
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
