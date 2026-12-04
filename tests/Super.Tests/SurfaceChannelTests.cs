using System.Numerics;
using Rendition;
using Super.Testing;

namespace Super.Tests;

public class SurfaceChannelTests
{
    // A mesh whose every vertex carries its own position in its first channel and its index in the last, so a vertex
    // moved without its channels reads someone else's.
    private static GeneratedMesh Marked() => Marked(Shapes.Box(Vector3.One));

    private static GeneratedMesh Marked(GeneratedMesh shape)
    {
        var box = shape with { Vertices = [.. shape.Vertices.Select(v => v with { Uv2 = Vector2.Zero })] };
        var channels = new Vector4[box.Vertices.Length * GeneratedMesh.ChannelsPerVertex];
        for (int i = 0; i < box.Vertices.Length; i++)
        {
            channels[i * 4] = new Vector4(box.Vertices[i].Position, 1f);
            channels[i * 4 + 3] = new Vector4(i);
        }

        return box with { Channels = channels };
    }

    private static void AssertEachVertexKeepsItsOwn(GeneratedMesh mesh)
    {
        Assert.NotNull(mesh.Channels);
        Assert.Equal(mesh.Vertices.Length * 4, mesh.Channels.Length);
        for (int i = 0; i < mesh.Vertices.Length; i++)
        {
            Assert.Equal(new Vector4(mesh.Vertices[i].Position, 1f), mesh.Channels[i * 4]);
        }
    }

    [Fact]
    public void Flat_gives_each_new_corner_the_channels_of_the_vertex_it_came_from()
    {
        var marked = Marked();

        var flat = Shapes.Flat(marked);

        Assert.True(flat.Vertices.Length > marked.Vertices.Length);
        AssertEachVertexKeepsItsOwn(flat);
        for (int corner = 0; corner < flat.Indices.Length; corner++)
        {
            Assert.Equal(new Vector4(marked.Indices[corner]), flat.Channels![flat.Indices[corner] * 4 + 3]);
        }
    }

    [Fact]
    public void Lightmap_uvs_split_vertices_with_their_channels()
    {
        // A sphere's vertices are shared across its curve, so its charts split many of them.
        var marked = Marked(Shapes.Sphere());

        var unwrapped = marked.WithLightmapUvs();

        Assert.NotEqual(marked.Vertices.Length, unwrapped.Vertices.Length);
        AssertEachVertexKeepsItsOwn(unwrapped);
        for (int corner = 0; corner < unwrapped.Indices.Length; corner++)
        {
            Assert.Equal(new Vector4(marked.Indices[corner]), unwrapped.Channels![unwrapped.Indices[corner] * 4 + 3]);
        }
    }

    [Fact]
    public void A_mesh_with_the_wrong_number_of_channels_is_refused()
    {
        var content = new Content(new MemoryContent());
        var mesh = Marked() with { Channels = new Vector4[5] };

        var refused = Assert.Throws<ArgumentException>(() => content.Mesh(mesh));

        Assert.StartsWith($"A mesh's channels must be 4 per vertex: {mesh.Vertices.Length * 4} for its {mesh.Vertices.Length} vertices, not 5.", refused.Message);
    }
}
