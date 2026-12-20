using System.Numerics;
using Rendition;
using Super.Testing;

namespace Super.Tests;

public sealed class MergedMeshTests
{
    private static readonly MergeOptions Exact = new() { Divisions = 0 };

    private static PreparedMesh Merge(MergeOptions? options, params GeneratedMesh[] meshes)
    {
        var content = new Content(new MemoryContent());
        var parts = meshes.Select((mesh, i) => new MergedPart(content.Mesh(mesh), Transform.At(new Vector3(i * 10f, 0f, 0f)))).ToArray();
        return Prepare(content, content.Models.Merged(parts, options));
    }

    private static PreparedMesh Prepare(Content content, ModelRef model) =>
        (PreparedMesh)ItemReads.Prepare(content.Store.Items[model.Index - 1], new MemoryContent());

    private static GeneratedMesh Box(Vector3 color, float opacity = 1f) =>
        Shapes.Box(Vector3.One, new Surface { Color = color, Opacity = opacity });

    /// <summary>The palette's pixel under a vertex's UV, read as nearest sampling does.</summary>
    private static (byte R, byte G, byte B) ColorAt(PreparedMesh merged, int vertex)
    {
        var texture = merged.OwnedTexture!;
        var uv = merged.Mesh.Vertices[vertex].Uv;
        int x = (int)(uv.X * texture.Width);
        int y = (int)(uv.Y * texture.Height);
        var pixel = texture.Mips[0].AsSpan((y * texture.Width + x) * 4, 4);
        return (pixel[0], pixel[1], pixel[2]);
    }

    private static (Vector3 Min, Vector3 Max) Bounds(GeneratedMesh mesh)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (uint index in mesh.Indices)
        {
            min = Vector3.Min(min, mesh.Vertices[index].Position);
            max = Vector3.Max(max, mesh.Vertices[index].Position);
        }

        return (min, max);
    }

    [Fact]
    public void Parts_become_one_mesh_that_covers_every_placement()
    {
        var merged = Merge(Exact, Box(Vector3.One), Box(Vector3.One)).Mesh;

        Assert.Equal(72, merged.Indices.Length);
        var (min, max) = Bounds(merged);
        Assert.Equal(new Vector3(-0.5f), min);
        Assert.Equal(new Vector3(10.5f, 0.5f, 0.5f), max);
    }

    [Fact]
    public void Each_part_reads_its_own_colour_from_the_palette()
    {
        var merged = Merge(Exact, Box(new Vector3(1f, 0f, 0f)), Box(new Vector3(0.5f)));

        // Linear 0.5 is 188 in sRGB.
        Assert.Equal(TextureFilter.Nearest, merged.OwnedTexture!.Filter);
        for (int i = 0; i < merged.Mesh.Vertices.Length; i++)
        {
            var expected = merged.Mesh.Vertices[i].Position.X > 5f ? ((byte)188, (byte)188, (byte)188) : ((byte)255, (byte)0, (byte)0);
            Assert.Equal(expected, ColorAt(merged, i));
        }
    }

    [Fact]
    public void The_merged_surface_is_white_so_the_palette_shows_as_it_is()
    {
        var merged = Merge(Exact, Box(new Vector3(1f, 0f, 0f))).Mesh;

        Assert.Equal(Vector3.One, merged.Surface.Color);
    }

    [Fact]
    public void A_tint_multiplies_the_parts_colour()
    {
        var content = new Content(new MemoryContent());
        var box = content.Mesh(Box(new Vector3(1f, 1f, 0f)));

        var merged = Prepare(content, content.Models.Merged([new MergedPart(box, Transform.Identity, new Vector3(0.5f, 1f, 1f))], Exact));

        Assert.Equal(((byte)188, (byte)255, (byte)0), ColorAt(merged, 0));
    }

    [Fact]
    public void Divisions_leave_a_round_part_with_fewer_triangles_inside_the_same_space()
    {
        var sphere = Shapes.Sphere(surface: new Surface());

        var merged = Merge(new MergeOptions { Divisions = 4 }, sphere).Mesh;

        Assert.InRange(merged.Indices.Length, 12, sphere.Indices.Length / 4);
        var (min, max) = Bounds(merged);
        Assert.All(new[] { min.X, min.Y, min.Z }, low => Assert.InRange(low, -0.5f, -0.3f));
        Assert.All(new[] { max.X, max.Y, max.Z }, high => Assert.InRange(high, 0.3f, 0.5f));
    }

    [Fact]
    public void The_merged_mesh_keeps_no_vertex_that_no_triangle_uses()
    {
        var merged = Merge(new MergeOptions { Divisions = 4 }, Shapes.Sphere(surface: new Surface())).Mesh;

        Assert.Equal(merged.Vertices.Length, merged.Indices.Distinct().Count());
    }

    [Fact]
    public void A_mirrored_part_keeps_its_faces_winding_the_way_they_did()
    {
        var content = new Content(new MemoryContent());
        var box = content.Mesh(Box(Vector3.One));
        var mirrored = new Transform(Vector3.Zero, Quaternion.Identity, new Vector3(-1f, 1f, 1f));

        var merged = Prepare(content, content.Models.Merged([new MergedPart(box, mirrored)], Exact)).Mesh;

        Assert.Equal(Winding(Box(Vector3.One)), Winding(merged));
        Assert.All(merged.Vertices, vertex => Assert.True(Vector3.Dot(vertex.Normal, vertex.Position) > 0f, "A normal points into the box."));
    }

    // For each triangle of a shape around zero, whether its corners run anticlockwise seen from outside.
    private static bool[] Winding(GeneratedMesh mesh)
    {
        var winding = new bool[mesh.Indices.Length / 3];
        for (int i = 0; i < winding.Length; i++)
        {
            var a = mesh.Vertices[mesh.Indices[i * 3]].Position;
            var b = mesh.Vertices[mesh.Indices[i * 3 + 1]].Position;
            var c = mesh.Vertices[mesh.Indices[i * 3 + 2]].Position;
            winding[i] = Vector3.Dot(Vector3.Cross(b - a, c - a), a + b + c) > 0f;
        }

        return winding;
    }

    [Fact]
    public void A_turned_part_turns_its_normals()
    {
        var content = new Content(new MemoryContent());
        var quad = content.Mesh(Shapes.Quad(Vector2.One, new Surface()));
        var before = Shapes.Quad(Vector2.One, new Surface()).Vertices[0].Normal;
        var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2f);

        var merged = Prepare(content, content.Models.Merged([new MergedPart(quad, new Transform(Vector3.Zero, turn, new Vector3(2f, 3f, 4f)))], Exact)).Mesh;

        var expected = Vector3.Transform(before, turn);
        Assert.Equal(expected.X, merged.Vertices[0].Normal.X, 4);
        Assert.Equal(expected.Y, merged.Vertices[0].Normal.Y, 4);
        Assert.Equal(expected.Z, merged.Vertices[0].Normal.Z, 4);
    }

    [Fact]
    public void A_glass_part_is_left_out()
    {
        var merged = Merge(Exact, Box(Vector3.One), Box(Vector3.One, opacity: 0.5f)).Mesh;

        Assert.Equal(36, merged.Indices.Length);
        Assert.Equal(0.5f, Bounds(merged).Max.X);
    }

    [Fact]
    public void Merging_only_glass_parts_throws_and_says_nothing_was_left()
    {
        var thrown = Assert.Throws<InvalidOperationException>(() => Merge(Exact, Box(Vector3.One, opacity: 0.5f)));

        Assert.Equal("Nothing was left to merge: every part is glass or cut out, and those are left out.", thrown.Message);
    }

    [Fact]
    public void A_cooked_model_gives_a_piece_for_each_solid_material_in_its_colour_times_its_textures_average()
    {
        var box = Box(Vector3.One);
        var model = new ModelData
        {
            Vertices = box.Vertices,
            Indices = box.Indices,
            Parts =
            [
                new ModelPart { FirstIndex = 0, IndexCount = 12, Material = 0 },
                new ModelPart { FirstIndex = 12, IndexCount = 12, Material = 1 },
                new ModelPart { FirstIndex = 24, IndexCount = 6, Material = 2 },
                new ModelPart { FirstIndex = 30, IndexCount = 6, Material = 3 },
            ],
            Materials =
            [
                new ModelMaterial { BaseColor = new Vector4(1f, 0f, 0f, 1f), BaseColorTexture = -1 },
                new ModelMaterial { BaseColor = Vector4.One, BaseColorTexture = -1, Flags = MaterialFlags.Transparent },
                new ModelMaterial { BaseColor = Vector4.One, BaseColorTexture = -1, AlphaCutoff = 0.5f },
                new ModelMaterial { BaseColor = new Vector4(0f, 1f, 0f, 1f), BaseColorTexture = 0 },
            ],
            Textures = [TextureData.FromPixels(2, 2, TextureKind.Color, [.. Enumerable.Repeat(new byte[] { 188, 188, 188, 255 }, 4).SelectMany(pixel => pixel)])],
        };

        var pieces = MeshMerge.PiecesOf(model).ToArray();

        Assert.Equal(2, pieces.Length);
        Assert.Equal(new Vector3(1f, 0f, 0f), pieces[0].Color);
        Assert.Equal(box.Indices[..12], pieces[0].Indices);
        // The texture is sRGB 188 all over, which is linear 0.5, and it multiplies the green.
        Assert.Equal(0f, pieces[1].Color.X);
        Assert.Equal(0.5f, pieces[1].Color.Y, 2);
        Assert.Equal(box.Indices[30..], pieces[1].Indices);
    }

    [Fact]
    public void Merging_a_built_in_shape_throws_and_says_what_to_make_instead()
    {
        var content = new Content(new MemoryContent());

        var thrown = Assert.Throws<ArgumentException>(() => content.Models.Merged([new MergedPart(ModelRef.Cube, Transform.Identity)]));

        Assert.StartsWith("Part 0 is a built-in shape, which can't be merged. Make one with Shapes, such as Shapes.Box, and merge that.", thrown.Message);
    }

    [Fact]
    public void Merging_no_parts_throws_and_says_so()
    {
        var content = new Content(new MemoryContent());

        var thrown = Assert.Throws<ArgumentException>(() => content.Models.Merged([]));

        Assert.StartsWith("A merged mesh needs at least one part.", thrown.Message);
    }

    [Fact]
    public void Merging_a_part_that_was_unloaded_throws_and_names_the_part()
    {
        var content = new Content(new MemoryContent());
        var box = content.Mesh(Box(Vector3.One));
        var gone = content.Mesh(Box(Vector3.One));
        content.Models.Unload(gone);

        var thrown = Assert.Throws<ArgumentException>(() => content.Models.Merged([new MergedPart(box, Transform.Identity), new MergedPart(gone, Transform.Identity)]));

        Assert.StartsWith($"parts[1] names {gone.Index}, which was unloaded.", thrown.Message);
    }

    [Fact]
    public void Negative_divisions_throw_and_say_what_fits()
    {
        var content = new Content(new MemoryContent());
        var box = content.Mesh(Box(Vector3.One));

        var thrown = Assert.Throws<ArgumentException>(() => content.Models.Merged([new MergedPart(box, Transform.Identity)], new MergeOptions { Divisions = -1 }));

        Assert.StartsWith("Divisions must be 0 or more, not -1.", thrown.Message);
    }
}
