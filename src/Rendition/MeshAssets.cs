using System.Numerics;
using System.Runtime.InteropServices;
using Rendition.Gpu;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// The renderer's meshes and the detail of their parts: made by handing their bytes to the next frame, and let go of
/// two frames after they're destroyed, along with the structures rays are traced through. Part of
/// <see cref="RendererAssets"/>.
/// </summary>
internal sealed class MeshAssets(
    SceneStores stores,
    Action<Func<BakeJob, bool>> stopBakesThat)
{
    /// <summary>See <see cref="RendererAssets.CreateMesh"/>.</summary>
    public MeshHandle Create(ReadOnlySpan<Vertex> vertices, ReadOnlySpan<uint> indices, ReadOnlySpan<Vector4> channels = default, MorphTargets? morphs = null)
    {
        if (!channels.IsEmpty && channels.Length != vertices.Length * Passes.SceneDraws.ChannelCount)
        {
            throw new ArgumentException(
                $"A mesh's channels must be {Passes.SceneDraws.ChannelCount} per vertex: {vertices.Length * Passes.SceneDraws.ChannelCount} for its {vertices.Length} vertices, not {channels.Length}.",
                nameof(channels));
        }

        // First, since it throws for a target that moves a vertex there isn't.
        var morphTable = morphs is { Deltas.Length: > 0 } ? morphs.Table(vertices.Length) : null;
        var vertexBuffer = Upload(MemoryMarshal.AsBytes(vertices), BufferUsage.Vertex);
        var indexBuffer = Upload(MemoryMarshal.AsBytes(indices), BufferUsage.Index);
        BufferId? channelBuffer = channels.IsEmpty ? null : Upload(MemoryMarshal.AsBytes(channels), BufferUsage.Vertex);
        return stores.Meshes.AddMesh(new Mesh(stores.Gpu, vertexBuffer, indexBuffer, (uint)indices.Length, channelBuffer)
        {
            CumulativeAreas = LightmapLayout.CumulativeAreas(vertices, indices),
            MorphTable = morphTable is null ? 0 : stores.Meshes.Morphs.Add(morphTable),
            VertexCapacity = vertices.Length,
            IndexCapacity = indices.Length,
        });
    }

    /// <summary>See <see cref="RendererDynamicDraws.CreateDynamicDrawItem"/>.</summary>
    public DrawItem CreateDynamic(MaterialHandle material, int vertexCapacity, int indexCapacity, bool channels)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(vertexCapacity, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(indexCapacity, 1);
        return new DrawItem
        {
            Mesh = CreateDynamicMesh(vertexCapacity, indexCapacity, channels),
            Material = material,
            Transform = Matrix4x4.Identity,
            Revision = 1,
        };
    }

    /// <summary>See <see cref="RendererDynamicDraws.WriteDynamicDrawItem"/>.</summary>
    public void WriteDynamic(ref DrawItem draw, ReadOnlySpan<Vertex> vertices, ReadOnlySpan<uint> indices, ReadOnlySpan<Vector4> channels)
    {
        if (draw.Revision == 0)
        {
            throw new ArgumentException("Only a draw made by CreateDynamicDrawItem can be written.", nameof(draw));
        }

        var mesh = stores.Meshes.LiveMesh(draw.Mesh);
        bool hasChannels = mesh.ChannelBuffer is not null;
        RequireWrite(hasChannels, vertices.Length, indices, channels.Length);

        if (vertices.Length > mesh.VertexCapacity || indices.Length > mesh.IndexCapacity)
        {
            // Too big for its buffers: new ones, with room to grow, and the old ones go as a destroyed mesh's do.
            Destroy(draw.Mesh);
            draw.Mesh = CreateDynamicMesh(
                Math.Max(vertices.Length, mesh.VertexCapacity * 2), Math.Max(indices.Length, mesh.IndexCapacity * 2), hasChannels);
            mesh = stores.Meshes.LiveMesh(draw.Mesh);
        }

        // Queued for the next frame's recording, after a barrier against the frames before it that read the buffers.
        stores.Gpu.WriteBuffer(mesh.VertexBuffer, 0, MemoryMarshal.AsBytes(vertices));
        stores.Gpu.WriteBuffer(mesh.IndexBuffer, 0, MemoryMarshal.AsBytes(indices));
        if (mesh.ChannelBuffer is { } channelBuffer)
        {
            stores.Gpu.WriteBuffer(channelBuffer, 0, MemoryMarshal.AsBytes(channels));
        }

        mesh.IndexCount = (uint)indices.Length;
        draw.FirstIndex = 0;
        draw.IndexCount = (uint)indices.Length;
        // 0 means a draw that never changes, so the count skips it when it wraps.
        draw.Revision = draw.Revision == int.MaxValue ? 1 : draw.Revision + 1;
    }

    // Throws unless the channels match the vertices, and the indices are whole triangles of vertices this write gives,
    // so none reads what an earlier write left in the buffer, or past its end.
    private static void RequireWrite(bool hasChannels, int vertexCount, ReadOnlySpan<uint> indices, int channelCount)
    {
        // An empty write is empty in channels too, whether or not the mesh has them.
        int needed = hasChannels ? vertexCount * Passes.SceneDraws.ChannelCount : 0;
        if (channelCount != needed)
        {
            throw new ArgumentException(hasChannels
                ? $"The mesh was made with channels, so it needs {Passes.SceneDraws.ChannelCount} per vertex: {needed} for its {vertexCount} vertices, not {channelCount}."
                : "The mesh was made without channels, so none can be written.", "channels");
        }

        if (indices.Length % 3 != 0)
        {
            throw new ArgumentException($"A mesh's indices are whole triangles, three each, not {indices.Length}.", nameof(indices));
        }

        foreach (uint index in indices)
        {
            if (index >= (uint)vertexCount)
            {
                throw new ArgumentException($"Index {index} is past the last of the {vertexCount} vertices.", nameof(indices));
            }
        }
    }

    // Buffers with room for a dynamic mesh, not made for tracing, since rays leave dynamic draws out.
    private MeshHandle CreateDynamicMesh(int vertexCapacity, int indexCapacity, bool channels)
    {
        var vertexBuffer = stores.Gpu.CreateBuffer(new BufferDescription(
            (long)vertexCapacity * Marshal.SizeOf<Vertex>(), BufferUsage.Vertex | BufferUsage.CopyDestination));
        var indexBuffer = stores.Gpu.CreateBuffer(new BufferDescription(
            (long)indexCapacity * sizeof(uint), BufferUsage.Index | BufferUsage.CopyDestination));
        BufferId? channelBuffer = channels
            ? stores.Gpu.CreateBuffer(new BufferDescription(
                (long)vertexCapacity * Passes.SceneDraws.ChannelCount * Marshal.SizeOf<Vector4>(), BufferUsage.Vertex | BufferUsage.CopyDestination))
            : null;
        return stores.Meshes.AddMesh(new Mesh(stores.Gpu, vertexBuffer, indexBuffer, 0, channelBuffer)
        {
            VertexCapacity = vertexCapacity,
            IndexCapacity = indexCapacity,
        });
    }

    /// <summary>See <see cref="RendererAssets.DestroyMesh"/>.</summary>
    public void Destroy(MeshHandle mesh)
    {
        var live = stores.Meshes.TakeMesh(mesh);
        stores.ShadowWorld.Changed();
        stores.Meshes.Morphs.Remove(live.MorphTable);

        // A mesh made this frame may still be waiting for its bytes. That copy must not
        // run into a buffer that is about to be freed.
        stores.Gpu.Queue.DropWrites(live.VertexBuffer);
        stores.Gpu.Queue.DropWrites(live.IndexBuffer);
        if (live.ChannelBuffer is { } channels)
        {
            stores.Gpu.Queue.DropWrites(channels);
        }

        stores.Retired.AfterLastSubmitted.FreedMeshes.Add(live);

        // A background bake still tracing it would read freed buffers.
        stopBakesThat(job => job.Area.Uses(mesh));

        // Its structures read its buffers, and its handle may go to another mesh, so they go with it.
        stores.Tracing?.Forget(mesh);
    }

    /// <summary>
    /// Uploads the parts of one mesh as draws the renderer can skip when they're out of view and, when
    /// <paramref name="simplify"/> is true, swap for simpler versions when they're small on screen. Each part's culling
    /// sphere is scaled by <paramref name="radiusScale"/>, and reaches as far as <paramref name="morphs"/> can move it.
    /// </summary>
    public DrawItem[] CreateDetailed(
        ReadOnlySpan<Vertex> vertices, ReadOnlySpan<uint> indices, ReadOnlySpan<ModelPart> parts,
        ReadOnlySpan<MaterialHandle> materials, bool simplify = true, float radiusScale = 1f, ReadOnlySpan<Vector4> channels = default,
        MorphTargets? morphs = null)
    {
        var allIndices = new List<uint>(indices.ToArray());
        var draws = new DrawItem[parts.Length];
        var details = new int[parts.Length];
        float reach = morphs?.Reach ?? 0f;
        for (int i = 0; i < parts.Length; i++)
        {
            ref readonly var part = ref parts[i];
            var partIndices = indices.Slice((int)part.FirstIndex, (int)part.IndexCount);
            var detail = simplify
                ? MeshDetail.Build(vertices, partIndices, allIndices)
                : MeshDetail.Full(vertices, partIndices);
            details[i] = stores.Meshes.AddDetail(detail.Grown(radiusScale, reach));
            draws[i] = new DrawItem
            {
                FirstIndex = part.FirstIndex,
                IndexCount = part.IndexCount,
                Material = materials[part.Material],
                Transform = Matrix4x4.Identity,
                Detail = new DetailHandle(details[i]),
            };
        }

        var mesh = Create(vertices, CollectionsMarshal.AsSpan(allIndices), channels, morphs);
        stores.Meshes.LiveMesh(mesh).Details = details;
        foreach (ref var draw in draws.AsSpan())
        {
            draw.Mesh = mesh;
        }

        return draws;
    }

    /// <summary>Where a live mesh's morph table starts in the frames' bone buffers, or 0 when it has none.</summary>
    public int MorphTableOf(MeshHandle mesh) => stores.Meshes.LiveMesh(mesh).MorphTable;

    /// <summary>See <see cref="RendererAssets.BoundsOf"/>.</summary>
    public BakeSphere BoundsOf(DetailHandle detail) => stores.Meshes.PartBounds(detail);

    // A buffer the next frame fills with the bytes. Where the device can trace, acceleration structure builds read it too.
    private BufferId Upload(ReadOnlySpan<byte> bytes, BufferUsage usage)
    {
        var description = new BufferDescription(bytes.Length, usage | BufferUsage.CopyDestination);
        var buffer = stores.Vulkan?.CreateTraceInput(description) ?? stores.Gpu.CreateBuffer(description);
        stores.Gpu.WriteBuffer(buffer, 0, bytes);
        return buffer;
    }
}

/// <summary>Draws whose meshes are written again whenever they change, such as a batch of sprites rebuilt as they move.</summary>
public static class RendererDynamicDraws
{
    /// <summary>
    /// Makes a draw with room for <paramref name="vertexCapacity"/> vertices and <paramref name="indexCapacity"/> indices.
    /// It has no triangles until <see cref="WriteDynamicDrawItem"/> gives it some. Unlike
    /// <see cref="RendererAssets.CreateDrawItem"/> it has no detail, so it's never culled or simplified, and rays leave it
    /// out. Let go of it with <see cref="RendererAssets.DestroyMesh"/> on its <see cref="DrawItem.Mesh"/>. With
    /// <paramref name="channels"/>, each write gives <see cref="Passes.SceneDraws.ChannelCount"/> channels per vertex.
    /// </summary>
    public static DrawItem CreateDynamicDrawItem(
        this RendererAssets assets, MaterialHandle material, int vertexCapacity, int indexCapacity, bool channels = false) =>
        assets.Meshes.CreateDynamic(material, vertexCapacity, indexCapacity, channels);

    /// <summary>
    /// Replaces the triangles of a draw made by <see cref="CreateDynamicDrawItem"/>. The bytes are copied at once and
    /// reach the GPU before the next frame draws, after the frames before it are done reading the old ones, so nothing
    /// is allocated for the mesh. A write past the draw's room moves it to new buffers with room for at least twice as
    /// much, which changes <see cref="DrawItem.Mesh"/>. Counts up <see cref="DrawItem.Revision"/>.
    /// </summary>
    public static void WriteDynamicDrawItem(this RendererAssets assets, ref DrawItem draw, ReadOnlySpan<Vertex> vertices,
        ReadOnlySpan<uint> indices, ReadOnlySpan<Vector4> channels = default) =>
        assets.Meshes.WriteDynamic(ref draw, vertices, indices, channels);
}
