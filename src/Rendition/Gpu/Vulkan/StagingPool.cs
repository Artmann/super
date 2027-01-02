using System.Numerics;
using Rendition.Vulkan;
using Silk.NET.Vulkan;

namespace Rendition.Gpu.Vulkan;

/// <summary>
/// Staging buffers kept for the next writes once the GPU is done copying out of them, so writing a buffer every frame
/// doesn't make and free one each time. A block comes back when it's disposed, which a frame does once its command
/// buffer has run. Sizes go up in powers of two from <see cref="Smallest"/>, so a write a little bigger than the last
/// still finds one; a block bigger than <see cref="Largest"/> is made to size and freed when it comes back, and no more
/// than <see cref="MostKept"/> bytes wait unused. Blocks no write needed for a while are freed by <see cref="Trim"/>, so
/// what a loading game wrote at once doesn't stay.
/// </summary>
internal sealed class StagingPool(VulkanContext context) : IDisposable
{
    public const ulong Smallest = 256;
    public const ulong Largest = 16 << 20;
    public const ulong MostKept = 64 << 20;

    /// <summary>How many calls of <see cref="Trim"/> a block stays unneeded before it's freed: 5 seconds at 60 frames a second, with two a frame.</summary>
    public const int TrimsKept = 600;

    /// <summary>The most blocks one <see cref="Trim"/> frees, so what a big load left doesn't all go in one frame.</summary>
    public const int FreedAtOnce = 4;

    // The blocks of one size that wait unused, the fewest that did since the count last started, as many as were never
    // needed, and how many of those are left to free.
    private sealed class Shelf
    {
        public Stack<StagingBlock> Blocks { get; } = [];
        public int Unneeded { get; set; }
        public int Leaving { get; set; }
    }

    private readonly Dictionary<ulong, Shelf> _free = [];
    // Blocks come back when a frame's fence has signalled, which needn't be the thread that writes.
    private readonly Lock _lock = new();
    private ulong _kept;
    private int _trims;
    private bool _disposed;

    /// <summary>How many staging buffers the pool has made.</summary>
    public int Made { get; private set; }

    /// <summary>How many bytes of blocks wait unused.</summary>
    public ulong Kept
    {
        get
        {
            lock (_lock)
            {
                return _kept;
            }
        }
    }

    /// <summary>A mapped block of at least <paramref name="size"/> bytes the GPU can copy from.</summary>
    public StagingBlock Take(ulong size)
    {
        ulong bucket = Bucket(size);
        lock (_lock)
        {
            if (_free.TryGetValue(bucket, out var shelf) && shelf.Blocks.TryPop(out var block))
            {
                shelf.Unneeded = Math.Min(shelf.Unneeded, shelf.Blocks.Count);
                shelf.Leaving = Math.Min(shelf.Leaving, shelf.Unneeded);
                _kept -= bucket;
                return block;
            }

            Made++;
        }

        return new StagingBlock(this, GpuBuffer.CreateHostVisible(context, bucket, BufferUsageFlags.TransferSrcBit), bucket);
    }

    /// <summary>
    /// Every <see cref="TrimsKept"/> calls, finds the blocks that waited unused all through them, and frees them over
    /// this call and the next, <see cref="FreedAtOnce"/> in each. Called each time the waiting writes are recorded, on
    /// the thread that makes buffers.
    /// </summary>
    public void Trim()
    {
        lock (_lock)
        {
            if (++_trims >= TrimsKept)
            {
                _trims = 0;
                foreach (var shelf in _free.Values)
                {
                    shelf.Leaving = shelf.Unneeded;
                    shelf.Unneeded = shelf.Blocks.Count;
                }
            }

            int left = FreedAtOnce;
            foreach (var (size, shelf) in _free)
            {
                for (; shelf.Leaving > 0 && left > 0; shelf.Leaving--, left--)
                {
                    shelf.Blocks.Pop().Buffer.Dispose();
                    shelf.Unneeded = Math.Min(shelf.Unneeded, shelf.Blocks.Count);
                    _kept -= size;
                }
            }
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            foreach (var shelf in _free.Values)
            {
                foreach (var block in shelf.Blocks)
                {
                    block.Buffer.Dispose();
                }
            }

            _free.Clear();
            _kept = 0;
        }
    }

    /// <summary>Keeps a block the GPU is done with, or frees it when it's too big or the pool is full.</summary>
    internal void Return(StagingBlock block)
    {
        lock (_lock)
        {
            if (!_disposed && block.Size <= Largest && _kept + block.Size <= MostKept)
            {
                if (!_free.TryGetValue(block.Size, out var shelf))
                {
                    shelf = new Shelf();
                    _free.Add(block.Size, shelf);
                }

                shelf.Blocks.Push(block);
                _kept += block.Size;
                return;
            }
        }

        block.Buffer.Dispose();
    }

    private static ulong Bucket(ulong size)
    {
        if (size <= Smallest)
        {
            return Smallest;
        }

        return size <= Largest ? BitOperations.RoundUpToPowerOf2(size) : size;
    }
}

/// <summary>A staging buffer from a <see cref="StagingPool"/>. Disposing it hands it back.</summary>
internal sealed class StagingBlock(StagingPool pool, GpuBuffer buffer, ulong size) : IDisposable
{
    public GpuBuffer Buffer { get; } = buffer;

    /// <summary>How many bytes the block holds, which may be more than a write puts in it.</summary>
    public ulong Size { get; } = size;

    public void Dispose() => pool.Return(this);
}
