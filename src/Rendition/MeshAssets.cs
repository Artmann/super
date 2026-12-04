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
    public MeshHandle Create(ReadOnlySpan<Vertex> vertices, ReadOnlySpan<uint> indices, ReadOnlySpan<Vector4> channels = default)
    {
        if (!channels.IsEmpty && channels.Length != vertices.Length * Passes.SceneDraws.ChannelCount)
        {
            throw new ArgumentException(
                $"A mesh's channels must be {Passes.SceneDraws.ChannelCount} per vertex: {vertices.Length * Passes.SceneDraws.ChannelCount} for its {vertices.Length} vertices, not {channels.Length}.",
                nameof(channels));
        }

        var vertexBuffer = Upload(MemoryMarshal.AsBytes(vertices), BufferUsage.Vertex);
        var indexBuffer = Upload(MemoryMarshal.AsBytes(indices), BufferUsage.Index);
        BufferId? channelBuffer = channels.IsEmpty ? null : Upload(MemoryMarshal.AsBytes(channels), BufferUsage.Vertex);
        return stores.Meshes.AddMesh(new Mesh(stores.Gpu, vertexBuffer, indexBuffer, (uint)indices.Length, channelBuffer)
        {
            CumulativeAreas = LightmapLayout.CumulativeAreas(vertices, indices),
        });
    }

    /// <summary>See <see cref="RendererAssets.DestroyMesh"/>.</summary>
    public void Destroy(MeshHandle mesh)
    {
        var live = stores.Meshes.TakeMesh(mesh);
        stores.ShadowWorld.Changed();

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
    /// sphere is scaled by <paramref name="radiusScale"/>.
    /// </summary>
    public DrawItem[] CreateDetailed(
        ReadOnlySpan<Vertex> vertices, ReadOnlySpan<uint> indices, ReadOnlySpan<ModelPart> parts,
        ReadOnlySpan<MaterialHandle> materials, bool simplify = true, float radiusScale = 1f, ReadOnlySpan<Vector4> channels = default)
    {
        var allIndices = new List<uint>(indices.ToArray());
        var draws = new DrawItem[parts.Length];
        var details = new int[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            ref readonly var part = ref parts[i];
            var partIndices = indices.Slice((int)part.FirstIndex, (int)part.IndexCount);
            var detail = simplify
                ? MeshDetail.Build(vertices, partIndices, allIndices)
                : MeshDetail.Full(vertices, partIndices);
            details[i] = stores.Meshes.AddDetail(detail with { Radius = detail.Radius * radiusScale });
            draws[i] = new DrawItem
            {
                FirstIndex = part.FirstIndex,
                IndexCount = part.IndexCount,
                Material = materials[part.Material],
                Transform = Matrix4x4.Identity,
                Detail = new DetailHandle(details[i]),
            };
        }

        var mesh = Create(vertices, CollectionsMarshal.AsSpan(allIndices), channels);
        stores.Meshes.LiveMesh(mesh).Details = details;
        foreach (ref var draw in draws.AsSpan())
        {
            draw.Mesh = mesh;
        }

        return draws;
    }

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
