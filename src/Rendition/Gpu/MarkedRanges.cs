namespace Rendition.Gpu;

/// <summary>
/// The byte ranges marked written in buffers the CPU writes in place, waiting to be sent to the GPU. A writer marks one
/// item at a time, often in a few buffers in turn, so a range that starts inside or just after one of the last few
/// marked in the same buffer grows that one instead. A frame of thousands of instances then sends a range or two per
/// buffer rather than one per instance, which matters most on the web, where each range is a call into the page.
/// </summary>
internal sealed class MarkedRanges
{
    /// <summary>How many of the latest ranges a new one may join.</summary>
    private const int Joinable = 4;

    private readonly List<(int Buffer, long Offset, long Length)> _ranges = [];

    /// <summary>The ranges marked since the last <see cref="Clear"/>, in the order they were first marked.</summary>
    public IReadOnlyList<(int Buffer, long Offset, long Length)> Ranges => _ranges;

    /// <summary>Marks <paramref name="length"/> bytes at <paramref name="offset"/> in <paramref name="buffer"/>. Nothing is kept for no bytes.</summary>
    public void Add(int buffer, long offset, long length)
    {
        if (length > 0 && !Extend(buffer, offset, length))
        {
            _ranges.Add((buffer, offset, length));
        }
    }

    /// <summary>Forgets the ranges marked in <paramref name="buffer"/>.</summary>
    public void Remove(int buffer) => _ranges.RemoveAll(range => range.Buffer == buffer);

    public void Clear() => _ranges.Clear();

    private bool Extend(int buffer, long offset, long length)
    {
        for (int i = _ranges.Count - 1; i >= Math.Max(0, _ranges.Count - Joinable); i--)
        {
            var last = _ranges[i];
            if (last.Buffer == buffer && offset >= last.Offset && offset <= last.Offset + last.Length)
            {
                _ranges[i] = last with { Length = Math.Max(last.Length, offset + length - last.Offset) };
                return true;
            }
        }

        return false;
    }
}
