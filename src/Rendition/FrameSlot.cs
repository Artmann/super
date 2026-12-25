using Rendition.Gpu;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// One of the frames that can be in flight at once: the buffers its shaders read, with the bind group that binds
/// them. Its command buffers and fence are the layer's; see <see cref="Gpu.Vulkan.VulkanFrames"/>.
/// </summary>
internal struct FrameSlot
{
    // The buffers the CPU writes each frame, made through the GPU layer: each writer marks what it wrote.
    public CpuBuffer Uniforms;
    // This frame's bone matrices, then last frame's for motion vectors, then the meshes' morph tables.
    public CpuBuffer Bones;
    // The MorphTables.Version the tables in Bones are from.
    public int MorphVersion;
    public InstanceBuffer Instances;
    public CpuBuffer Lights;
    public CpuBuffer ShadowTiles;
    // The cluster pass's light lists, which stay on the GPU; FrameSlots destroys them.
    public BufferId Clusters;
    // The reflection probes the view sees, in the order they blend, as light_data.glsl reads them at binding 13.
    public CpuBuffer ReflectionProbes;
    // The frame's suns and placed chunks, as chunks.glsl reads them at binding 11. See GpuChunk.
    public CpuBuffer Chunks;
    // The frame group over these buffers, made again when the instance or bone buffers grow.
    public BindGroupId Group;
    // How many times the groups have been made. A group another view made over this slot's buffers is stale once this moves on.
    public int GroupsMade;
    // The frame's uniforms with the capture from above for a camera, and the group that reads them in place of
    // Uniforms. Written only on frames that capture.
    public CpuBuffer OverheadUniforms;
    public BindGroupId OverheadGroup;

    /// <summary>Frees what the slot holds. The layer's buffers go too, so this runs before the layer is disposed.</summary>
    public readonly void Dispose()
    {
        Uniforms.Dispose();
        OverheadUniforms.Dispose();
        Bones.Dispose();
        Instances.Dispose();
        Lights.Dispose();
        ShadowTiles.Dispose();
        ReflectionProbes.Dispose();
        Chunks.Dispose();
    }
}
