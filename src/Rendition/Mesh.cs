using Rendition.Gpu;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// A mesh's vertex and index buffers, which the GPU layer made and destroys when the mesh is disposed. Baking and
/// tracing read the Vulkan buffers behind them through <see cref="MeshBuffers"/>.
/// </summary>
internal sealed class Mesh : IDisposable
{
    private readonly GpuDevice _gpu;

    public Mesh(GpuDevice gpu, BufferId vertices, BufferId indices, uint indexCount, BufferId? channels = null)
    {
        ChannelBuffer = channels;
        _gpu = gpu;
        VertexBuffer = vertices;
        IndexBuffer = indices;
        IndexCount = indexCount;
    }

    /// <summary>The GPU layer the buffers are on.</summary>
    public GpuDevice Gpu => _gpu;

    /// <summary>How many indices the mesh has now. A dynamic mesh's changes with each write, up to <see cref="IndexCapacity"/>.</summary>
    public uint IndexCount { get; set; }

    /// <summary>How many vertices the vertex buffer holds room for: the vertex count, or a dynamic mesh's capacity.</summary>
    public int VertexCapacity { get; init; }

    /// <summary>How many indices the index buffer holds room for: the index count, or a dynamic mesh's capacity.</summary>
    public int IndexCapacity { get; init; }

    /// <summary>The vertices as the GPU layer knows them.</summary>
    public BufferId VertexBuffer { get; }

    /// <summary>
    /// The vertices' channels, four <see cref="System.Numerics.Vector4"/>s each, read by surface shaders that ask for
    /// them, or null for a mesh with none. See <see cref="Passes.SceneDraws.ChannelVertices"/>.
    /// </summary>
    public BufferId? ChannelBuffer { get; }

    /// <summary>Where the mesh's morph table starts in the frames' bone buffers, or 0 for a mesh with no morph targets.</summary>
    public int MorphTable { get; init; }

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
        if (ChannelBuffer is { } channels)
        {
            _gpu.Destroy(channels);
        }
    }
}
