using System.Runtime.Versioning;

namespace Rendition.Gpu.Web;

/// <summary>
/// The buffers of the browser's GPU layer. WebGPU has no buffer that is both mapped and read by shaders, so a buffer the
/// CPU writes in place has a copy here, and the bytes marked written go to the page with <c>queue.writeBuffer</c> before
/// the next submit. A buffer the CPU reads has a buffer of the page's own beside it that it can map.
/// </summary>
[SupportedOSPlatform("browser")]
internal sealed class WebBuffers(Func<int> nextId)
{
    private readonly Dictionary<int, BufferDescription> _made = [];
    private readonly Dictionary<int, byte[]> _copies = [];
    private readonly List<(int Buffer, long Offset, long Length)> _marked = [];
    private readonly HashSet<int> _reading = [];

    public BufferId Create(in BufferDescription description)
    {
        if (description.Usage.HasFlag(BufferUsage.CpuWrites) && description.Usage.HasFlag(BufferUsage.CopyDestination))
        {
            throw new ArgumentException($"A buffer the CPU writes in place isn't also {nameof(BufferUsage.CopyDestination)}.", nameof(description));
        }

        if (description.Usage.HasFlag(BufferUsage.CpuReads) && !description.Usage.HasFlag(BufferUsage.CopyDestination))
        {
            throw new ArgumentException($"A buffer the CPU reads is {nameof(BufferUsage.CopyDestination)} too, as WebGPU asks.", nameof(description));
        }

        int id = nextId();
        // WebGPU sizes buffers in whole words.
        long size = (description.Size + 3) & ~3L;
        WebCalls.CreateBuffer(id, size, WebFormats.Usage(description.Usage), description.Usage.HasFlag(BufferUsage.CpuReads));
        _made[id] = description;
        if (description.Usage.HasFlag(BufferUsage.CpuWrites))
        {
            _copies[id] = new byte[size];
        }

        return new BufferId(id);
    }

    public void Write(BufferId buffer, long offset, ReadOnlySpan<byte> bytes)
    {
        var made = Made(buffer);
        if (!made.Usage.HasFlag(BufferUsage.CopyDestination))
        {
            throw new InvalidOperationException($"Only a buffer made with {nameof(BufferUsage.CopyDestination)} can be written.");
        }

        CheckRange(made, offset, bytes.Length);
        WebCalls.WriteBuffer(buffer.Value, offset, WebPageCalls.Writable(bytes));
    }

    public Span<byte> Mapped(BufferId buffer) =>
        _copies.TryGetValue(buffer.Value, out var copy)
            ? copy.AsSpan(0, (int)Made(buffer).Size)
            : throw new InvalidOperationException($"Only a buffer made with {nameof(BufferUsage.CpuWrites)} is written in place.");

    public void MarkWritten(BufferId buffer, long offset, long length)
    {
        if (!_copies.ContainsKey(buffer.Value))
        {
            throw new InvalidOperationException($"Only a buffer made with {nameof(BufferUsage.CpuWrites)} is written in place.");
        }

        CheckRange(Made(buffer), offset, length);
        _marked.Add((buffer.Value, offset, length));
    }

    /// <summary>Sends the bytes marked written since the last push, as they stand now, ahead of the next submit.</summary>
    public void Push()
    {
        foreach (var (buffer, offset, length) in _marked)
        {
            WebCalls.WriteBuffer(buffer, offset, _copies[buffer].AsSpan((int)offset, (int)length));
        }

        _marked.Clear();
    }

    public bool Read(BufferId buffer, Span<byte> bytes)
    {
        var made = Made(buffer);
        if (!made.Usage.HasFlag(BufferUsage.CpuReads))
        {
            throw new InvalidOperationException($"Only a buffer made with {nameof(BufferUsage.CpuReads)} can be read back.");
        }

        if (bytes.Length > made.Size)
        {
            throw new ArgumentException($"The buffer holds {made.Size} bytes, not {bytes.Length}.", nameof(bytes));
        }

        if (_reading.Add(buffer.Value))
        {
            WebCalls.ReadBuffer(buffer.Value);
            return false;
        }

        if (!WebCalls.TakeRead(buffer.Value, bytes))
        {
            return false;
        }

        _reading.Remove(buffer.Value);
        return true;
    }

    /// <summary>Drops the marked writes still waiting for <paramref name="buffer"/>.</summary>
    public void Drop(BufferId buffer) => _marked.RemoveAll(mark => mark.Buffer == buffer.Value);

    public void Destroy(BufferId buffer)
    {
        Drop(buffer);
        _made.Remove(buffer.Value);
        _copies.Remove(buffer.Value);
        _reading.Remove(buffer.Value);
        WebCalls.DestroyBuffer(buffer.Value);
    }

    private BufferDescription Made(BufferId buffer) =>
        _made.TryGetValue(buffer.Value, out var made) ? made : throw new ArgumentException($"There is no buffer {buffer.Value}.", nameof(buffer));

    private static void CheckRange(in BufferDescription made, long offset, long length)
    {
        if (offset < 0 || length < 0 || offset % 4 != 0 || length % 4 != 0 || offset + length > made.Size)
        {
            throw new ArgumentOutOfRangeException(nameof(offset),
                $"Bytes {offset} to {offset + length} are not whole 4-byte words inside a buffer of {made.Size} bytes.");
        }
    }
}
