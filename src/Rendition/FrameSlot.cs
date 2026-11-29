using Silk.NET.Vulkan;
using Rendition.Vulkan;
using Semaphore = Silk.NET.Vulkan.Semaphore;
using Rendition.Gpu;

namespace Rendition;

/// <summary>
/// One of the frames that can be in flight at once: its command buffer, its fence, and the buffers its
/// shaders read, with the descriptor set that binds them.
/// </summary>
internal struct FrameSlot
{
    public CommandPool CommandPool;
    public CommandBuffer CommandBuffer;
    // The GPU layer's buffer and texture writes, submitted just before CommandBuffer, so a write made while the frame
    // is recorded lands before the frame runs, as WebGPU's writes land before the next submit.
    public CommandBuffer Writes;
    public Fence InFlight;
    // The buffers the CPU writes each frame, made through the GPU layer: each writer marks what it wrote.
    public CpuBuffer Uniforms;
    // This frame's bone matrices, then last frame's for motion vectors.
    public CpuBuffer Bones;
    public InstanceBuffer Instances;
    public CpuBuffer Lights;
    public CpuBuffer ShadowTiles;
    public GpuBuffer Clusters;
    // The reflection probes the view sees, in the order they blend, as light_data.glsl reads them at binding 13.
    public CpuBuffer ReflectionProbes;
    // The frame's suns and placed chunks, as chunks.glsl reads them at binding 11. See GpuChunk.
    public CpuBuffer Chunks;
    public DescriptorSet Set;

    /// <summary>Frees what the slot holds. The layer's buffers go too, so this runs before the layer is disposed.</summary>
    public readonly unsafe void Dispose(Vk api, Device device)
    {
        Uniforms.Dispose();
        Bones.Dispose();
        Instances.Dispose();
        Lights.Dispose();
        ShadowTiles.Dispose();
        Clusters.Dispose();
        ReflectionProbes.Dispose();
        Chunks.Dispose();
        api.DestroyFence(device, InFlight, null);
        api.DestroyCommandPool(device, CommandPool, null);
    }
}
