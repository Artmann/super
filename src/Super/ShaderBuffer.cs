using System.Runtime.InteropServices;
using Rendition;

namespace Super;

/// <summary>
/// A block of GPU memory that compute shaders read and write, kept from frame to frame. Bind it each frame with
/// <see cref="ViewShaderInputs.Buffer"/>. Write it from the game thread; writes reach the GPU before the dispatches of
/// the next frame that binds it, and until then they wait in a copy the buffer keeps of what was written, so writing
/// every frame takes no more memory than the buffer's size and allocates nothing. A readable buffer can be copied back with <see cref="ViewShaderInputs.ReadBack"/> and taken a few
/// frames later with <see cref="TryRead"/>.
/// </summary>
public sealed class ShaderBuffer : IDisposable
{
    // What the CPU wrote, and the byte ranges of it not yet sent, sorted and never touching, so bytes the GPU changed
    // between two writes are never sent over.
    private readonly List<(int Start, int End)> _dirty = [];
    private byte[]? _written;
    private RendererStorageBuffers? _owner;
    private StorageBufferHandle _handle;

    /// <summary>Makes a buffer of <paramref name="size"/> bytes, a whole number of 4-byte words, filled with zeros.</summary>
    public ShaderBuffer(int size, bool readable = false)
    {
        if (size <= 0 || size % 4 != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(size), "A shader buffer is a positive whole number of 4-byte words.");
        }

        Size = size;
        Readable = readable;
    }

    /// <summary>The size in bytes.</summary>
    public int Size { get; }

    /// <summary>Whether the CPU can read the buffer back.</summary>
    public bool Readable { get; }

    /// <summary>Whether <see cref="Dispose"/> has let go of the buffer.</summary>
    public bool IsDisposed { get; private set; }

    /// <summary>
    /// The frame whose dispatches the last <see cref="TryRead"/> holds, as the renderer counts the frames it records
    /// from 1, or -1 before the first. Compare two to see how many frames apart they were.
    /// </summary>
    public long ReadFrame { get; private set; } = -1;

    /// <summary>Copies <paramref name="bytes"/> into the buffer from <paramref name="offset"/>, both whole 4-byte words.</summary>
    public void Write(int offset, ReadOnlySpan<byte> bytes)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (offset < 0 || offset % 4 != 0 || bytes.Length % 4 != 0 || offset > Size - bytes.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(offset), "The write must be whole 4-byte words inside the buffer.");
        }

        if (bytes.IsEmpty)
        {
            return;
        }

        bytes.CopyTo((_written ??= new byte[Size]).AsSpan(offset));
        MarkDirty(offset, offset + bytes.Length);
    }

    /// <summary>The byte ranges written since the buffer last went to the GPU, as start and end.</summary>
    internal IReadOnlyList<(int Start, int End)> Unsent => _dirty;

    // Adds a range to the unsent ones, joining it with every one it overlaps or touches.
    private void MarkDirty(int start, int end)
    {
        int i = 0;
        while (i < _dirty.Count && _dirty[i].End < start)
        {
            i++;
        }

        while (i < _dirty.Count && _dirty[i].Start <= end)
        {
            start = Math.Min(start, _dirty[i].Start);
            end = Math.Max(end, _dirty[i].End);
            _dirty.RemoveAt(i);
        }

        _dirty.Insert(i, (start, end));
    }

    /// <summary>Copies <paramref name="items"/> into the buffer from <paramref name="offset"/> bytes in.</summary>
    public void Write<T>(int offset, ReadOnlySpan<T> items) where T : unmanaged => Write(offset, MemoryMarshal.AsBytes(items));

    /// <summary>
    /// Takes the newest copy <see cref="ViewShaderInputs.ReadBack"/> asked for, once it has arrived. Fills the start of
    /// <paramref name="bytes"/> and returns true once per copy; false while nothing new has arrived.
    /// </summary>
    public bool TryRead(Span<byte> bytes)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (!Readable)
        {
            throw new InvalidOperationException("The buffer was not made readable.");
        }

        if (_owner is null || !_owner.TryRead(_handle, bytes, out long frame))
        {
            return false;
        }

        ReadFrame = frame;
        return true;
    }

    /// <summary>Reads the newest copy as items of <typeparamref name="T"/>, as <see cref="TryRead"/> does.</summary>
    public bool TryRead<T>(Span<T> items) where T : unmanaged => TryRead(MemoryMarshal.AsBytes(items));

    /// <summary>Lets go of the GPU memory once no frame in flight uses it.</summary>
    public void Dispose()
    {
        if (IsDisposed)
        {
            return;
        }

        IsDisposed = true;
        _dirty.Clear();
        _written = null;
        _owner?.Destroy(_handle);
        _owner = null;
    }

    /// <summary>The renderer's buffer, made on first use, with the writes since the last frame sent to it.</summary>
    internal StorageBufferHandle Prepare(RendererStorageBuffers buffers)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (_owner is null)
        {
            _handle = buffers.Create(Size, Readable);
            _owner = buffers;
        }
        else if (_owner != buffers)
        {
            throw new InvalidOperationException("A shader buffer belongs to the first renderer that used it.");
        }

        foreach (var (start, end) in _dirty)
        {
            buffers.Write(_handle, start, _written.AsSpan(start, end - start));
        }

        _dirty.Clear();
        return _handle;
    }
}
