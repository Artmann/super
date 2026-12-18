using Rendition.Gpu;

namespace Rendition;

/// <summary>A storage buffer that game compute shaders read and write, made with <see cref="RendererStorageBuffers.Create"/>.</summary>
public readonly record struct StorageBufferHandle(int Index);

/// <summary>Reaches a renderer's storage buffers.</summary>
public static class RendererStorageBufferAccess
{
    /// <summary>Storage buffers for the game's compute shaders.</summary>
    public static RendererStorageBuffers StorageBuffers(this Renderer renderer) => renderer.FrameParts.FrameStages.StorageBuffers;
}

/// <summary>
/// The game's storage buffers, reached through <see cref="RendererStorageBufferAccess.StorageBuffers"/>. Each is a GPU buffer the CPU
/// can write into and, when made readable, a second buffer it is copied into for the CPU to read back without
/// waiting. The GPU layer frees what is still live when the renderer closes.
/// </summary>
public sealed class RendererStorageBuffers
{
    // What a new buffer is cleared from, a block at a time, so making one allocates nothing its size.
    private static readonly byte[] Zeros = new byte[64 * 1024];

    private readonly SceneStores _stores;
    private readonly Dictionary<int, Entry> _live = [];
    private int _next = 1;

    internal RendererStorageBuffers(SceneStores stores) => _stores = stores;

    /// <summary>
    /// Makes a storage buffer of <paramref name="size"/> bytes, a whole number of 4-byte words, filled with zeros, for
    /// game compute shaders to read and write. A <paramref name="readable"/> buffer can also be read back by the CPU
    /// with <see cref="TryRead"/>.
    /// </summary>
    public StorageBufferHandle Create(int size, bool readable = false)
    {
        if (size <= 0 || size % 4 != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(size), "A storage buffer is a positive whole number of 4-byte words.");
        }

        var gpu = _stores.Gpu;
        var buffer = gpu.CreateBuffer(new BufferDescription(size, BufferUsage.Storage | BufferUsage.CopyDestination | BufferUsage.CopySource));
        var read = readable ? gpu.CreateBuffer(new BufferDescription(size, BufferUsage.CopyDestination | BufferUsage.CpuReads)) : default;
        // A buffer starts as zeros, as a texture's pixels do.
        for (int offset = 0; offset < size; offset += Zeros.Length)
        {
            gpu.WriteBuffer(buffer, offset, Zeros.AsSpan(0, Math.Min(Zeros.Length, size - offset)));
        }

        int index = _next++;
        _live.Add(index, new Entry(gpu, buffer, read, size));
        return new StorageBufferHandle(index);
    }

    /// <summary>
    /// Copies <paramref name="bytes"/> into the buffer from <paramref name="offset"/>, both whole 4-byte words. The
    /// bytes are taken at once and land before the next frame's compute dispatches.
    /// </summary>
    public void Write(StorageBufferHandle handle, int offset, ReadOnlySpan<byte> bytes)
    {
        var entry = EntryOf(handle);
        if (offset < 0 || offset % 4 != 0 || bytes.Length % 4 != 0 || offset > entry.Size - bytes.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(offset), "The write must be whole 4-byte words inside the buffer.");
        }

        if (!bytes.IsEmpty)
        {
            _stores.Gpu.WriteBuffer(entry.Buffer, offset, bytes);
        }
    }

    /// <summary>Lets go of a storage buffer once no frame in flight can use it.</summary>
    public void Destroy(StorageBufferHandle handle)
    {
        var entry = EntryOf(handle);
        _live.Remove(handle.Index);
        _stores.Retired.AfterLastSubmitted.FreedOthers.Add(entry);
    }

    /// <summary>
    /// Takes the newest read of a readable buffer that <see cref="FrameShaderInputs.ReadBacks"/> asked for, once it has
    /// arrived, a few frames after the frame that asked. Returns false when nothing new has arrived since the last
    /// time it returned true. <paramref name="frame"/> is the frame that asked, whose dispatches the read holds, as
    /// the renderer counts the frames it records from 1.
    /// </summary>
    public bool TryRead(StorageBufferHandle handle, Span<byte> bytes, out long frame)
    {
        var entry = EntryOf(handle);
        if (entry.Read.Value == 0)
        {
            throw new InvalidOperationException("The storage buffer was not made readable.");
        }

        if (bytes.Length > entry.Size)
        {
            throw new ArgumentException("The span is longer than the buffer.", nameof(bytes));
        }

        frame = entry.ReadFrame;
        if (entry.Taken == entry.ReadFrame || entry.Latest is null)
        {
            return false;
        }

        entry.Latest.AsSpan(0, bytes.Length).CopyTo(bytes);
        entry.Taken = entry.ReadFrame;
        return true;
    }

    /// <summary>
    /// A handle for a buffer of <paramref name="size"/> bytes that the renderer made and frees itself, such as the
    /// placings of simulated particles drawn as models, so it can be drawn from as a game's buffer is.
    /// </summary>
    internal StorageBufferHandle Adopt(BufferId buffer, int size)
    {
        int index = _next++;
        _live.Add(index, new Entry(_stores.Gpu, buffer, default, size));
        return new StorageBufferHandle(index);
    }

    /// <summary>The GPU buffer behind a handle, for a frame's compute bind groups.</summary>
    internal BufferId BufferOf(StorageBufferHandle handle) => EntryOf(handle).Buffer;

    /// <summary>The size of a buffer in bytes, which throws for one that doesn't exist.</summary>
    internal int SizeOf(StorageBufferHandle handle) => EntryOf(handle).Size;

    /// <summary>Picks up the reads that have arrived since the last frame.</summary>
    internal void Collect()
    {
        foreach (var entry in _live.Values)
        {
            if (entry.Pending && _stores.Gpu.Read(entry.Read, entry.Latest ??= new byte[entry.Size]))
            {
                entry.Pending = false;
                entry.ReadFrame = entry.Asked;
            }
        }
    }

    /// <summary>
    /// Records a copy of the buffer for the CPU to read, after the frame's dispatches, unless a read of it is still on
    /// the way. Returns whether it did. <paramref name="frame"/> is the frame being recorded, which the read is stamped with.
    /// </summary>
    internal bool RecordRead(CommandList list, StorageBufferHandle handle, long frame)
    {
        var entry = EntryOf(handle);
        if (entry.Read.Value == 0)
        {
            throw new InvalidOperationException("Only a storage buffer made readable can be read back.");
        }

        if (entry.Pending)
        {
            return false;
        }

        list.Copy(entry.Buffer, 0, entry.Read, 0, entry.Size);
        // The first Read after the copy asks for the bytes; they come in a later Collect.
        _stores.Gpu.Read(entry.Read, (entry.Latest ??= new byte[entry.Size]).AsSpan(0, 0));
        entry.Pending = true;
        entry.Asked = frame;
        return true;
    }

    private Entry EntryOf(StorageBufferHandle handle) =>
        _live.TryGetValue(handle.Index, out var entry) ? entry : throw new ArgumentException("The storage buffer does not exist.", nameof(handle));

    private sealed class Entry(GpuDevice gpu, BufferId buffer, BufferId read, int size) : IDisposable
    {
        public BufferId Buffer { get; } = buffer;
        public BufferId Read { get; } = read;
        public int Size { get; } = size;
        public bool Pending { get; set; }
        public byte[]? Latest { get; set; }
        public long Asked { get; set; }
        public long ReadFrame { get; set; } = -1;
        public long Taken { get; set; } = -1;

        public void Dispose()
        {
            gpu.Destroy(Buffer);
            if (Read.Value != 0)
            {
                gpu.Destroy(Read);
            }
        }
    }
}
