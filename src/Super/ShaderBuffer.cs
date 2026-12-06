using System.Runtime.InteropServices;
using Rendition;

namespace Super;

/// <summary>
/// A block of GPU memory that compute shaders read and write, kept from frame to frame. Bind it each frame with
/// <see cref="ViewShaderInputs.Buffer"/>. Write it from the game thread; writes reach the GPU before that frame's
/// dispatches. A readable buffer can be copied back with <see cref="ViewShaderInputs.ReadBack"/> and taken a few
/// frames later with <see cref="TryRead"/>.
/// </summary>
public sealed class ShaderBuffer : IDisposable
{
    private readonly List<(int Offset, byte[] Bytes)> _writes = [];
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
    /// The frame number the last <see cref="TryRead"/> came from, as the renderer counts frames, or -1 before the first.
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

        if (!bytes.IsEmpty)
        {
            _writes.Add((offset, bytes.ToArray()));
        }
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
        _writes.Clear();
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

        foreach (var (offset, bytes) in _writes)
        {
            buffers.Write(_handle, offset, bytes);
        }

        _writes.Clear();
        return _handle;
    }
}
