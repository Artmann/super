using Rendition.Gpu.Vulkan;

namespace Rendition.Vulkan;

/// <summary>The Vulkan buffers behind a <see cref="Mesh"/>'s, for baking and tracing, which only run on Vulkan.</summary>
internal static class MeshBuffers
{
    /// <summary>The Vulkan buffer behind <see cref="Mesh.VertexBuffer"/>.</summary>
    public static GpuBuffer Vertices(this Mesh mesh) => ((VulkanGpu)mesh.Gpu).Bridge.BufferOf(mesh.VertexBuffer);

    /// <summary>The Vulkan buffer behind <see cref="Mesh.IndexBuffer"/>.</summary>
    public static GpuBuffer Indices(this Mesh mesh) => ((VulkanGpu)mesh.Gpu).Bridge.BufferOf(mesh.IndexBuffer);
}
