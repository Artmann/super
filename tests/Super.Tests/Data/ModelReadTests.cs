using System.Numerics;
using Rendition;
using Super.Testing;

namespace Super.Tests.Data;

public class ModelReadTests
{
    private static readonly Vertex[] Corners =
    [
        new(new Vector3(0f, 0f, 0f), Vector3.UnitY, new Vector4(1f, 0f, 0f, 1f), new Vector2(0f, 0f)),
        new(new Vector3(0f, 0f, 2f), Vector3.UnitY, new Vector4(1f, 0f, 0f, 1f), new Vector2(0f, 1f)),
        new(new Vector3(3f, 0f, 2f), Vector3.UnitY, new Vector4(1f, 0f, 0f, 1f), new Vector2(1f, 1f)),
        new(new Vector3(3f, 0f, 0f), Vector3.UnitY, new Vector4(1f, 0f, 0f, 1f), new Vector2(1f, 0f)),
    ];

    private static byte[] Model() => new ModelData
    {
        Vertices = Corners,
        Indices = [0, 1, 2, 0, 2, 3],
        Parts = [new ModelPart { IndexCount = 3 }, new ModelPart { FirstIndex = 3, IndexCount = 3 }],
        Materials = [new ModelMaterial()],
        Textures = [],
    }.ToBytes();

    private static Content Holding(byte[] model) => new(new MeshMaskContentTests.ModelFiles("floor.glb", model, streamOnly: true));

    [Fact]
    public void A_model_is_read_with_every_part_s_triangles_and_the_given_surface()
    {
        var content = Holding(Model());
        var surface = new Surface { Color = new Vector3(1f, 0.5f, 0f) };

        var mesh = content.Models.Read("floor.glb", surface);

        Assert.Equal(Corners.Select(corner => corner.Position), mesh.Vertices.Select(vertex => vertex.Position));
        Assert.Equal(Corners.Select(corner => corner.Uv), mesh.Vertices.Select(vertex => vertex.Uv));
        Assert.Equal([0u, 1, 2, 0, 2, 3], mesh.Indices);
        Assert.Same(surface, mesh.Surface);
    }

    [Fact]
    public void Reading_a_model_names_nothing_until_the_mesh_is_handed_over()
    {
        var content = Holding(Model());

        var mesh = content.Models.Read("floor.glb", new Surface());

        Assert.Empty(content.Store.Items);
        content.Mesh(mesh);
        Assert.Single(content.Store.Items);
    }

    [Fact]
    public void Each_read_gives_vertices_of_its_own()
    {
        var content = Holding(Model());
        content.Models.Read("floor.glb", new Surface()).Vertices[2].Position = Vector3.Zero;

        Assert.Equal(new Vector3(3f, 0f, 2f), content.Models.Read("floor.glb", new Surface()).Vertices[2].Position);
    }

    [Fact]
    public void A_name_that_is_no_model_says_so()
    {
        var content = new Content(new MemoryContent { ["items/axe.json"] = "{}" });

        var missing = Assert.Throws<ContentException>(() => content.Models.Read("gone.glb", new Surface()));
        var other = Assert.Throws<ContentException>(() => content.Models.Read("items/axe.json", new Surface()));

        Assert.Contains("gone.glb isn't in the cooked content.", missing.Message);
        Assert.Contains("items/axe.json is a", other.Message);
    }

    [Fact]
    public void A_damaged_model_is_named()
    {
        var content = Holding(Model()[..40]);

        var error = Assert.Throws<ContentException>(() => content.Models.Read("floor.glb", new Surface()));

        Assert.Contains("Could not read the model floor.glb: ", error.Message);
    }

    [Fact]
    public void A_model_with_a_skeleton_is_refused()
    {
        var content = Holding(CookedContentTests.RiggedModel());

        var error = Assert.Throws<ContentException>(() => content.Models.Read("floor.glb", new Surface()));

        Assert.Contains("floor.glb has a skeleton, and only a still model can be read as a mesh.", error.Message);
    }
}
