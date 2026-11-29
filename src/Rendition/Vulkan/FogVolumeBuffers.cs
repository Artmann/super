using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Rendition.Passes;
using Silk.NET.Vulkan;

namespace Rendition.Vulkan;

/// <summary>
/// The fog volumes the volumetric fog's inject pass reads, one buffer the CPU writes for each of its two descriptor
/// sets, at binding 5. A set is bound every other frame that draws the fog, and two frames are in flight at most, so
/// the frame that last read a buffer has finished by the time it is written again.
/// </summary>
internal sealed unsafe class FogVolumeBuffers : IDisposable
{
    /// <summary>The binding the buffers take in the fog passes' set.</summary>
    public const uint Binding = 5;

    private readonly CpuBuffer[] _buffers = new CpuBuffer[2];

    public FogVolumeBuffers((VulkanContext Context, VulkanGpu Gpu) device, ReadOnlySpan<DescriptorSet> sets)
    {
        var (context, gpu) = device;
        var infos = stackalloc DescriptorBufferInfo[2];
        var writes = stackalloc WriteDescriptorSet[2];
        for (int i = 0; i < 2; i++)
        {
            _buffers[i] = CpuBuffer.Create(gpu, (long)FogVolumeBatch.MaxVolumes * FogVolumePack.Stride, BufferUsage.Storage);
            infos[i] = new DescriptorBufferInfo(gpu.Bridge.BufferOf(_buffers[i].Id).Handle, 0, Vk.WholeSize);
            writes[i] = Descriptors.BufferWrite(sets[i], Binding, &infos[i]);
        }

        context.Api.UpdateDescriptorSets(context.Device, 2, writes, 0, null);
    }

    /// <summary>Writes the volumes into the buffer the set given reads, at most <see cref="FogVolumeBatch.MaxVolumes"/>.</summary>
    public void Write(int set, ReadOnlySpan<FogVolumeDraw> volumes)
    {
        var buffer = _buffers[set];
        FogVolumePack.Pack(volumes, buffer.Items<GpuFogVolume>(0, FogVolumeBatch.MaxVolumes));
        buffer.Mark(0, (long)volumes.Length * sizeof(GpuFogVolume));
    }

    public void Dispose()
    {
        _buffers[0].Dispose();
        _buffers[1].Dispose();
    }
}
