using Silk.NET.Vulkan;
using Buffer = Silk.NET.Vulkan.Buffer;

namespace Rendition.Vulkan;

/// <summary>A GPU buffer sub-allocated from <see cref="GpuMemory"/>. See "GPU layer" in docs/design/gpu-layer.md.</summary>
internal sealed unsafe class GpuBuffer : IDisposable
{
    private readonly VulkanContext _context;
    private readonly GpuAllocation _allocation;

    public readonly Buffer Handle;
    public readonly ulong Size;

    /// <summary>CPU-visible address, or null for device-local buffers.</summary>
    public readonly void* Mapped;

    /// <summary>
    /// The address a shader or an acceleration structure build reads the buffer by, or 0 when the buffer was made
    /// without <see cref="BufferUsageFlags.ShaderDeviceAddressBit"/> or the device can't trace.
    /// </summary>
    public readonly ulong Address;

    /// <summary>
    /// The usage flags a buffer needs to be read by an acceleration structure build: its own address, and being
    /// allowed as a build input. None where the device can't trace, so those buffers are made exactly as before.
    /// </summary>
    public static BufferUsageFlags TraceInput(VulkanContext context) =>
        context.CanTrace
            ? BufferUsageFlags.ShaderDeviceAddressBit | BufferUsageFlags.AccelerationStructureBuildInputReadOnlyBitKhr
            : 0;

    public GpuBuffer(VulkanContext context, ulong size, BufferUsageFlags usage, MemoryPropertyFlags properties)
    {
        _context = context;
        Size = size;
        var api = context.Api;

        var bufferInfo = new BufferCreateInfo
        {
            SType = StructureType.BufferCreateInfo,
            Size = size,
            Usage = usage,
            SharingMode = SharingMode.Exclusive,
        };
        api.CreateBuffer(context.Device, &bufferInfo, null, out Handle).Check();

        api.GetBufferMemoryRequirements(context.Device, Handle, out var requirements);
        _allocation = context.Memory.AllocateBuffer(requirements, properties);
        api.BindBufferMemory(context.Device, Handle, _allocation.Memory, _allocation.Offset).Check();
        Mapped = _allocation.Mapped;

        if (context.CanTrace && (usage & BufferUsageFlags.ShaderDeviceAddressBit) != 0)
        {
            var addressInfo = new BufferDeviceAddressInfo { SType = StructureType.BufferDeviceAddressInfo, Buffer = Handle };
            Address = api.GetBufferDeviceAddress(context.Device, &addressInfo);
        }
    }

    /// <summary>
    /// A buffer the CPU reads or writes through <see cref="Mapped"/>. With <paramref name="cached"/> it asks for memory
    /// the CPU reads quickly, for a buffer it reads back; without, the memory may be the kind that is quick to write and
    /// many times slower to read.
    /// </summary>
    public static GpuBuffer CreateHostVisible(VulkanContext context, ulong size, BufferUsageFlags usage, bool cached = false) =>
        new(context, size, usage,
            MemoryPropertyFlags.HostVisibleBit | MemoryPropertyFlags.HostCoherentBit | (cached ? MemoryPropertyFlags.HostCachedBit : 0));

    public void Dispose()
    {
        _context.Api.DestroyBuffer(_context.Device, Handle, null);
        _context.Memory.Free(_allocation);
    }
}
