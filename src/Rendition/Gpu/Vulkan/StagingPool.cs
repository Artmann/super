using System.Numerics;
using Rendition.Vulkan;
using Silk.NET.Vulkan;

namespace Rendition.Gpu.Vulkan;

/// <summary>
/// Staging buffers kept for the next writes once the GPU is done copying out of them, so writing a buffer every frame
/// doesn't make and free one each time. A block comes back when it's disposed, which a frame does once its command
/// buffer has run. Sizes go up in powers of two from <see cref="Smallest"/>, so a write a little bigger than the last
/// still finds one; a block bigger than <see cref="Largest"/> is made to size and freed when it comes back, and no more
/// than <see cref="MostKept"/> bytes wait unused.
/// </summary>
internal sealed class StagingPool(VulkanContext context) : IDisposable
{
    public const ulong Smallest = 256;
    public const ulong Largest = 16 << 20;
    public const ulong MostKept = 64 << 20;

    private readonly Dictionary<ulong, Stack<StagingBlock>> _free = [];
    // Blocks come back when a frame's fence has signalled, which needn't be the thread that writes.
    private readonly Lock _lock = new();
    private ulong _kept;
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
            if (_free.TryGetValue(bucket, out var blocks) && blocks.TryPop(out var block))
            {
                _kept -= bucket;
                return block;
            }

            Made++;
        }

        return new StagingBlock(this, GpuBuffer.CreateHostVisible(context, bucket, BufferUsageFlags.TransferSrcBit), bucket);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
            foreach (var blocks in _free.Values)
            {
                foreach (var block in blocks)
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
                if (!_free.TryGetValue(block.Size, out var blocks))
                {
                    blocks = new Stack<StagingBlock>();
                    _free.Add(block.Size, blocks);
                }

                blocks.Push(block);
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
