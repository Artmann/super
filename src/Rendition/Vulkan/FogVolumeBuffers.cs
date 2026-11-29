using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Rendition.Passes;

namespace Rendition.Vulkan;

/// <summary>
/// The fog volumes the volumetric fog's inject pass reads, one buffer the CPU writes for each of its two bind groups.
/// A group is bound every other frame that draws the fog, and two frames are in flight at most, so the frame that last
/// read a buffer has finished by the time it is written again.
/// </summary>
internal sealed unsafe class FogVolumeBuffers : IDisposable
{
    private readonly CpuBuffer[] _buffers = new CpuBuffer[2];

    public FogVolumeBuffers(VulkanGpu gpu)
    {
        for (int i = 0; i < 2; i++)
        {
            _buffers[i] = CpuBuffer.Create(gpu, (long)FogVolumeBatch.MaxVolumes * FogVolumePack.Stride, BufferUsage.Storage);
        }

        Ids = [_buffers[0].Id, _buffers[1].Id];
    }

    /// <summary>The two buffers, in the order of the groups that read them.</summary>
    public BufferId[] Ids { get; }

    /// <summary>Writes the volumes into the buffer the group given reads, at most <see cref="FogVolumeBatch.MaxVolumes"/>.</summary>
    public void Write(int group, ReadOnlySpan<FogVolumeDraw> volumes)
    {
        var buffer = _buffers[group];
        FogVolumePack.Pack(volumes, buffer.Items<GpuFogVolume>(0, FogVolumeBatch.MaxVolumes));
        buffer.Mark(0, (long)volumes.Length * sizeof(GpuFogVolume));
    }

    public void Dispose()
    {
        _buffers[0].Dispose();
        _buffers[1].Dispose();
    }
}
