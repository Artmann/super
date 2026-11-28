using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// A mesh's vertex and index buffers, which the GPU layer made and destroys when the mesh is disposed. Baking and
/// tracing read the Vulkan buffers behind them, as <see cref="Vertices"/> and <see cref="Indices"/>.
/// </summary>
internal sealed class Mesh : IDisposable
{
    private readonly VulkanGpu _gpu;

    public Mesh(VulkanGpu gpu, BufferId vertices, BufferId indices, uint indexCount)
    {
        _gpu = gpu;
        VertexBuffer = vertices;
        IndexBuffer = indices;
        Vertices = gpu.Bridge.BufferOf(vertices);
        Indices = gpu.Bridge.BufferOf(indices);
        IndexCount = indexCount;
    }

    /// <summary>The Vulkan buffer behind <see cref="VertexBuffer"/>, for baking and tracing.</summary>
    public GpuBuffer Vertices { get; }

    /// <summary>The Vulkan buffer behind <see cref="IndexBuffer"/>, for baking and tracing.</summary>
    public GpuBuffer Indices { get; }

    public uint IndexCount { get; }

    /// <summary>The vertices as the GPU layer knows them.</summary>
    public BufferId VertexBuffer { get; }

    /// <summary>The indices as the GPU layer knows them.</summary>
    public BufferId IndexBuffer { get; }

    /// <summary>The running total of the mesh's triangle areas, found when it was made. See <see cref="LightmapLayout.CumulativeAreas"/>.</summary>
    public float[] CumulativeAreas { get; set; } = [0f];

    /// <summary>The detail entries made for this mesh's parts, freed with it.</summary>
    public int[] Details { get; set; } = [];

    public void Dispose()
    {
        _gpu.Destroy(VertexBuffer);
        _gpu.Destroy(IndexBuffer);
    }
}
