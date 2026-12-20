using Silk.NET.Vulkan;

namespace Rendition.Vulkan;

/// <summary>A range of device memory handed out by <see cref="GpuMemory"/>.</summary>
internal readonly unsafe struct GpuAllocation
{
    public DeviceMemory Memory { get; init; }
    public ulong Offset { get; init; }
    public ulong Size { get; init; }

    /// <summary>CPU address of the range, or null when the memory isn't host visible.</summary>
    public void* Mapped { get; init; }

    /// <summary>Which pool and block the range came from, or -1 for a dedicated allocation.</summary>
    internal int Pool { get; init; }
    internal int Block { get; init; }
}

/// <summary>
/// Sub-allocates all device memory from 16 MB blocks, one set of pools per memory type and
/// kept apart for buffers, images and render targets. Anything larger than <see cref="LargestShared"/> gets its own allocation.
/// A block left empty goes back to the device, but for one a pool keeps for the next allocation.
/// Host-visible blocks are mapped once for their whole life. See "GPU layer" in docs/design/gpu-layer.md. With canTrace, every allocation
/// allows a device address. With the device's <see cref="DeviceAbilities.MemoryPriority"/>, render targets' blocks have the
/// highest priority, so they are the last to be moved to system memory when GPU memory runs short.
/// </summary>
internal sealed unsafe class GpuMemory(Vk api, PhysicalDevice physicalDevice, Device device, bool canTrace, DeviceAbilities? abilities = null) : IDisposable
{
    /// <summary>
    /// Small enough that the part-filled last block of each pool wastes little, as a renderer has several pools, and
    /// large enough that a big scene stays far from the thousands of allocations a device may refuse.
    /// </summary>
    public const ulong BlockSize = 16 * 1024 * 1024;

    /// <summary>
    /// The most an allocation takes of a shared block. Bigger ones, such as screen-sized targets, fit a block so badly
    /// that they would leave much of it empty, and on their own they go back to the device as they are freed.
    /// </summary>
    public const ulong LargestShared = BlockSize / 4;

    /// <summary>The priority of render targets' memory, which every frame reads and writes, out of 0 to 1.</summary>
    public const float TargetPriority = 1f;

    /// <summary>The priority of all other memory: Vulkan's default, which memory made without one has.</summary>
    public const float DefaultPriority = 0.5f;

    private sealed class Block(DeviceMemory memory, ulong size, byte* mapped)
    {
        public readonly DeviceMemory Memory = memory;
        public readonly MemoryArena Arena = new(size);
        public readonly byte* Mapped = mapped;
    }

    private sealed class Pool(uint memoryType, bool images, bool hostVisible, float priority)
    {
        public readonly uint MemoryType = memoryType;
        public readonly bool Images = images;
        public readonly bool HostVisible = hostVisible;
        public readonly float Priority = priority;

        // By the index allocations carry, so a block given back to the device leaves null for the next one made.
        public readonly List<Block?> Blocks = [];

        /// <summary>Adds a block, in the place of one given back if there is one, and returns its index.</summary>
        public int Add(Block block)
        {
            int index = Blocks.IndexOf(null);
            if (index < 0)
            {
                Blocks.Add(block);
                return Blocks.Count - 1;
            }

            Blocks[index] = block;
            return index;
        }

        /// <summary>Whether a block is empty and another is too, so the pool has one to spare.</summary>
        public bool CanSpare(int index) =>
            Blocks[index]!.Arena.IsEmpty && Blocks.Where((block, i) => i != index && block is { Arena.IsEmpty: true }).Any();
    }

    private readonly List<Pool> _pools = [];

    // Bytes in allocations too large to share a block, which each have their own memory.
    private ulong _dedicated;

    /// <summary>Bytes handed out and still in use, in the blocks and in allocations of their own.</summary>
    public ulong UsedBytes
    {
        get
        {
            ulong used = _dedicated;
            foreach (var pool in _pools)
            {
                foreach (var block in pool.Blocks)
                {
                    used += block?.Arena.Used ?? 0;
                }
            }

            return used;
        }
    }

    /// <summary>Bytes taken from the device: every block whole, and the allocations of their own.</summary>
    public ulong ReservedBytes
    {
        get
        {
            ulong reserved = _dedicated;
            foreach (var pool in _pools)
            {
                reserved += (ulong)pool.Blocks.Count(block => block is not null) * BlockSize;
            }

            return reserved;
        }
    }

    /// <summary>
    /// The device-local memory this process uses, its budget and its size, in the largest device-local heap. A discrete
    /// GPU's small device-local heap the CPU can write is a window onto the same memory, so it isn't counted again.
    /// </summary>
    public GpuMemoryBudget DeviceBudget()
    {
        if (abilities is not { MemoryBudget: true })
        {
            return default;
        }

        var budget = new PhysicalDeviceMemoryBudgetPropertiesEXT { SType = StructureType.PhysicalDeviceMemoryBudgetPropertiesExt };
        var properties = new PhysicalDeviceMemoryProperties2 { SType = StructureType.PhysicalDeviceMemoryProperties2, PNext = &budget };
        api.GetPhysicalDeviceMemoryProperties2(physicalDevice, &properties);
        var largest = default(GpuMemoryBudget);
        for (int i = 0; i < properties.MemoryProperties.MemoryHeapCount; i++)
        {
            var heap = properties.MemoryProperties.MemoryHeaps[i];
            if ((heap.Flags & MemoryHeapFlags.DeviceLocalBit) != 0 && (long)heap.Size > largest.Size)
            {
                largest = new GpuMemoryBudget((long)budget.HeapUsage[i], (long)budget.HeapBudget[i], (long)heap.Size);
            }
        }

        return largest;
    }

    public GpuAllocation AllocateBuffer(in MemoryRequirements requirements, MemoryPropertyFlags properties) =>
        Allocate(requirements, properties, images: false, DefaultPriority);

    /// <summary>Memory for an image; a <paramref name="target"/>, drawn to or written by compute, gets <see cref="TargetPriority"/>.</summary>
    public GpuAllocation AllocateImage(in MemoryRequirements requirements, MemoryPropertyFlags properties, bool target = false) =>
        Allocate(requirements, properties, images: true, target ? TargetPriority : DefaultPriority);

    public void Free(in GpuAllocation allocation)
    {
        if (allocation.Pool < 0)
        {
            api.FreeMemory(device, allocation.Memory, null);
            _dedicated -= allocation.Size;
            return;
        }

        var pool = _pools[allocation.Pool];
        var block = pool.Blocks[allocation.Block]!;
        block.Arena.Free(allocation.Offset);
        if (pool.CanSpare(allocation.Block))
        {
            api.FreeMemory(device, block.Memory, null);
            pool.Blocks[allocation.Block] = null;
        }
    }

    public void Dispose()
    {
        foreach (var pool in _pools)
        {
            foreach (var block in pool.Blocks)
            {
                if (block is not null)
                {
                    api.FreeMemory(device, block.Memory, null);
                }
            }
        }

        _pools.Clear();
    }

    private GpuAllocation Allocate(in MemoryRequirements requirements, MemoryPropertyFlags properties, bool images, float priority)
    {
        uint memoryType = FindMemoryType(requirements.MemoryTypeBits, properties);
        bool hostVisible = (properties & MemoryPropertyFlags.HostVisibleBit) != 0;

        if (requirements.Size > LargestShared)
        {
            var memory = AllocateRaw(requirements.Size, memoryType, hostVisible, priority, out byte* mapped);
            _dedicated += requirements.Size;
            return new GpuAllocation { Memory = memory, Size = requirements.Size, Mapped = mapped, Pool = -1, Block = -1 };
        }

        int poolIndex = FindPool(memoryType, images, hostVisible, priority);
        var pool = _pools[poolIndex];
        for (int i = 0; i < pool.Blocks.Count; i++)
        {
            if (pool.Blocks[i] is { } kept && kept.Arena.TryAllocate(requirements.Size, requirements.Alignment, out ulong offset))
            {
                return Make(kept, poolIndex, i, offset, requirements.Size);
            }
        }

        var blockMemory = AllocateRaw(BlockSize, memoryType, hostVisible, priority, out byte* blockMapped);
        var block = new Block(blockMemory, BlockSize, blockMapped);
        int index = pool.Add(block);
        if (!block.Arena.TryAllocate(requirements.Size, requirements.Alignment, out ulong fresh))
        {
            throw new InvalidOperationException("A fresh memory block could not fit the request.");
        }

        return Make(block, poolIndex, index, fresh, requirements.Size);
    }

    private static GpuAllocation Make(Block block, int pool, int index, ulong offset, ulong size) => new()
    {
        Memory = block.Memory,
        Offset = offset,
        Size = size,
        Mapped = block.Mapped == null ? null : block.Mapped + offset,
        Pool = pool,
        Block = index,
    };

    private uint FindMemoryType(uint typeBits, MemoryPropertyFlags required)
    {
        api.GetPhysicalDeviceMemoryProperties(physicalDevice, out var memory);
        for (int i = 0; i < memory.MemoryTypeCount; i++)
        {
            if ((typeBits & (1u << i)) != 0 && (memory.MemoryTypes[i].PropertyFlags & required) == required)
            {
                return (uint)i;
            }
        }

        // Cached memory is only quicker to read, so a device without it gives the plain kind.
        if ((required & MemoryPropertyFlags.HostCachedBit) != 0)
        {
            return FindMemoryType(typeBits, required & ~MemoryPropertyFlags.HostCachedBit);
        }

        throw new InvalidOperationException($"No GPU memory type supports {required}.");
    }

    private int FindPool(uint memoryType, bool images, bool hostVisible, float priority)
    {
        for (int i = 0; i < _pools.Count; i++)
        {
            var pool = _pools[i];
            if (pool.MemoryType == memoryType && pool.Images == images && pool.HostVisible == hostVisible && pool.Priority == priority)
            {
                return i;
            }
        }

        _pools.Add(new Pool(memoryType, images, hostVisible, priority));
        return _pools.Count - 1;
    }

    private DeviceMemory AllocateRaw(ulong size, uint memoryType, bool hostVisible, float priority, out byte* mapped)
    {
        // Without the device's memory priorities the allocation is exactly what it always was.
        var priorityInfo = new MemoryPriorityAllocateInfoEXT { SType = StructureType.MemoryPriorityAllocateInfoExt, Priority = priority };
        void* next = abilities is { MemoryPriority: true } ? &priorityInfo : null;

        // A buffer can only have a device address if its memory was allocated to allow one. That is asked of every
        // allocation where the device can trace, so a mesh made later for tracing never needs its own block. A device
        // without bufferDeviceAddress must not be asked, so there the allocation is exactly what it always was.
        var addressFlags = new MemoryAllocateFlagsInfo
        {
            SType = StructureType.MemoryAllocateFlagsInfo,
            PNext = next,
            Flags = MemoryAllocateFlags.DeviceAddressBit,
        };
        var allocInfo = new MemoryAllocateInfo
        {
            SType = StructureType.MemoryAllocateInfo,
            PNext = canTrace ? &addressFlags : next,
            AllocationSize = size,
            MemoryTypeIndex = memoryType,
        };
        api.AllocateMemory(device, &allocInfo, null, out var memory).Check();

        mapped = null;
        if (hostVisible)
        {
            void* pointer;
            api.MapMemory(device, memory, 0, Vk.WholeSize, 0, &pointer).Check();
            mapped = (byte*)pointer;
        }

        return memory;
    }
}
