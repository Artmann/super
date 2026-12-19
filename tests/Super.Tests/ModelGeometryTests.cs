using System.Numerics;
using Rendition;

namespace Super.Tests;

/// <summary>A model's vertices and indices as its file keeps them: packed, and inside the file or in an object of their own.</summary>
public sealed class ModelGeometryTests
{
    private static Vertex Corner(float x, Vector3 normal, float side = 1f) =>
        new(new Vector3(x, 2f, 3f), normal, new Vector4(Vector3.Normalize(Vector3.Cross(normal, new Vector3(0.3f, 0.5f, 0.7f))), side), new Vector2(x, 0.25f));

    private static Vertex[] Triangle() =>
    [
        Corner(0f, Vector3.UnitY),
        Corner(1f, Vector3.Normalize(new Vector3(1f, -2f, 3f)), side: -1f),
        Corner(2f, Vector3.Normalize(new Vector3(-1f, 0.5f, -4f))),
    ];

    private static ModelData Model(Vertex[] vertices, uint[] indices, float roughness = 0.5f) => new()
    {
        Vertices = vertices,
        Indices = indices,
        Parts = [new ModelPart { FirstIndex = 0, IndexCount = (uint)indices.Length, Material = 0 }],
        Materials = [new ModelMaterial { Roughness = roughness }],
        Textures = [],
    };

    private static (Vertex[] Vertices, uint[] Indices) Unpack(byte[] packed) =>
        ModelGeometry.Unpack(new MemoryStream(packed), "hero.glb");

    private static float Degrees(Vector3 a, Vector3 b) =>
        MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b)), -1f, 1f)) * 180f / MathF.PI;

    [Fact]
    public void Positions_uvs_and_indices_come_back_exactly()
    {
        var (vertices, indices) = Unpack(ModelGeometry.Pack(Triangle(), [2, 0, 1]));

        Assert.Equal(new uint[] { 2, 0, 1 }, indices);
        Assert.Equal([new Vector3(0f, 2f, 3f), new Vector3(1f, 2f, 3f), new Vector3(2f, 2f, 3f)], vertices.Select(v => v.Position));
        Assert.Equal([new Vector2(0f, 0.25f), new Vector2(1f, 0.25f), new Vector2(2f, 0.25f)], vertices.Select(v => v.Uv));
    }

    [Fact]
    public void Normals_and_tangents_come_back_within_a_hundredth_of_a_degree_with_their_side()
    {
        var before = Triangle();

        var (after, _) = Unpack(ModelGeometry.Pack(before, [0, 1, 2]));

        for (int i = 0; i < before.Length; i++)
        {
            Assert.InRange(Degrees(before[i].Normal, after[i].Normal), 0f, 0.01f);
            Assert.InRange(Degrees(before[i].Tangent.AsVector3(), after[i].Tangent.AsVector3()), 0f, 0.01f);
            Assert.Equal(before[i].Tangent.W, after[i].Tangent.W);
        }
    }

    [Theory]
    [InlineData(1f, 0f, 0f)]
    [InlineData(-1f, 0f, 0f)]
    [InlineData(0f, 1f, 0f)]
    [InlineData(0f, -1f, 0f)]
    [InlineData(0f, 0f, 1f)]
    [InlineData(0f, 0f, -1f)]
    [InlineData(1f, 1f, -1f)]
    [InlineData(-1f, -1f, -1f)]
    [InlineData(-0.2f, 0.9f, -0.01f)]
    [InlineData(0.001f, -0.002f, -1f)]
    public void A_direction_survives_packing_whichever_way_it_points(float x, float y, float z)
    {
        var direction = Vector3.Normalize(new Vector3(x, y, z));

        var unpacked = ModelGeometry.UnpackDirection(ModelGeometry.PackDirection(direction, -1f), out float sign);

        Assert.InRange(Degrees(direction, unpacked), 0f, 0.01f);
        Assert.Equal(1f, unpacked.Length(), 5);
        Assert.Equal(-1f, sign);
    }

    [Fact]
    public void A_mesh_without_skin_or_second_uvs_takes_28_bytes_a_vertex_and_2_an_index()
    {
        byte[] packed = ModelGeometry.Pack(Triangle(), [0, 1, 2]);

        // 13 bytes of header, then for each of 3 vertices a position (12), a uv (8), a normal (4) and a tangent (4).
        Assert.Equal(13 + 3 * 28 + 3 * 2, packed.Length);
    }

    [Fact]
    public void Skin_and_second_uvs_are_kept_when_a_vertex_has_them()
    {
        var before = Triangle();
        before[1].SetSkin([(3, 0.75f), (7, 0.25f)]);
        before[2].Uv2 = new Vector2(0.125f, 0.875f);

        byte[] packed = ModelGeometry.Pack(before, [0, 1, 2]);
        var (after, _) = Unpack(packed);

        Assert.Equal(13 + 3 * 44 + 3 * 2, packed.Length);
        Assert.Equal(before.Select(v => (v.Joints, v.Weights, v.Uv2)), after.Select(v => (v.Joints, v.Weights, v.Uv2)));
        Assert.NotEqual(0u, after[1].Weights);
    }

    [Fact]
    public void Directions_that_are_not_length_1_are_kept_as_they_are()
    {
        var before = Triangle();
        before[0].Normal = Vector3.Zero;
        before[1].Tangent = new Vector4(0f, 0f, 0f, 1f);
        before[2].Normal = new Vector3(0f, 2f, 0f);

        var (after, _) = Unpack(ModelGeometry.Pack(before, [0, 1, 2]));

        Assert.Equal(before.Select(v => (v.Normal, v.Tangent)), after.Select(v => (v.Normal, v.Tangent)));
    }

    [Fact]
    public void A_mesh_with_more_vertices_than_two_bytes_count_keeps_its_high_indices()
    {
        var vertices = new Vertex[65537];
        Array.Fill(vertices, Corner(0f, Vector3.UnitY));

        var (after, indices) = Unpack(ModelGeometry.Pack(vertices, [0, 65535, 65536]));

        Assert.Equal(65537, after.Length);
        Assert.Equal(new uint[] { 0, 65535, 65536 }, indices);
    }

    [Fact]
    public void The_last_vertex_two_bytes_can_name_is_still_reached()
    {
        var vertices = new Vertex[65536];
        Array.Fill(vertices, Corner(0f, Vector3.UnitY));

        byte[] packed = ModelGeometry.Pack(vertices, [0, 1, 65535]);

        Assert.Equal(13 + 65536 * 28 + 3 * 2, packed.Length);
        Assert.Equal(new uint[] { 0, 1, 65535 }, Unpack(packed).Indices);
    }

    [Fact]
    public void Models_that_differ_only_in_their_materials_share_one_mesh()
    {
        var kept = new Dictionary<string, byte[]>();
        string Keep(byte[] geometry)
        {
            string name = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(geometry));
            kept[name] = geometry;
            return name;
        }

        byte[] rough = Model(Triangle(), [0, 1, 2], roughness: 0.9f).ToBytes(shareGeometry: Keep);
        byte[] smooth = Model(Triangle(), [0, 1, 2], roughness: 0.1f).ToBytes(shareGeometry: Keep);

        Assert.NotEqual(rough, smooth);
        Assert.Single(kept);
        var read = ModelFile.Read(new MemoryStream(smooth), "hero.glb", shared: name => new MemoryStream(kept[name]));
        Assert.Equal(new uint[] { 0, 1, 2 }, read.Indices);
        Assert.Equal(new Vector3(2f, 2f, 3f), read.Vertices[2].Position);
        Assert.Equal(0.1f, read.Materials[0].Roughness);
    }

    [Fact]
    public void A_model_with_its_mesh_inside_reads_on_its_own()
    {
        byte[] bytes = Model(Triangle(), [2, 1, 0]).ToBytes();

        var read = ModelFile.Read(new MemoryStream(bytes), "hero.glb");

        Assert.Equal(new uint[] { 2, 1, 0 }, read.Indices);
        Assert.Equal(3, read.Vertices.Length);
        Assert.Single(read.Parts);
    }

    [Fact]
    public void A_model_with_its_mesh_elsewhere_says_how_to_read_it()
    {
        byte[] bytes = Model(Triangle(), [0, 1, 2]).ToBytes(shareGeometry: _ => "abc");

        var exception = Assert.Throws<InvalidDataException>(() => ModelFile.Read(new MemoryStream(bytes), "hero.glb"));

        Assert.Equal(
            "hero.glb keeps its geometry in the cooked content beside it, so read it through Content, or cook it with super-cook file.",
            exception.Message);
    }

    [Fact]
    public void Bytes_that_are_not_geometry_are_refused()
    {
        byte[] packed = ModelGeometry.Pack(Triangle(), [0, 1, 2]);
        packed[0] ^= 0xFF;

        var exception = Assert.Throws<InvalidDataException>(() => Unpack(packed));

        Assert.Equal("hero.glb is damaged: its geometry doesn't start as geometry does. Cook it again.", exception.Message);
    }

    [Fact]
    public void Geometry_that_says_it_holds_something_unknown_is_refused()
    {
        byte[] packed = ModelGeometry.Pack(Triangle(), [0, 1, 2]);
        packed[4] |= 0x80;

        var exception = Assert.Throws<InvalidDataException>(() => Unpack(packed));

        Assert.Equal("hero.glb is damaged: its geometry doesn't start as geometry does. Cook it again.", exception.Message);
    }
}
