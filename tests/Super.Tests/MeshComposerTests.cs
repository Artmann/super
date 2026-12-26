using System.Numerics;
using Rendition;

namespace Super.Tests;

public class MeshComposerTests
{
    private static (Vector3 Min, Vector3 Max) Bounds(GeneratedMesh mesh)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var vertex in mesh.Vertices)
        {
            min = Vector3.Min(min, vertex.Position);
            max = Vector3.Max(max, vertex.Position);
        }

        return (min, max);
    }

    private static IEnumerable<(Vector3 A, Vector3 B, Vector3 C)> Triangles(GeneratedMesh mesh)
    {
        for (int i = 0; i < mesh.Indices.Length; i += 3)
        {
            yield return (mesh.Vertices[mesh.Indices[i]].Position, mesh.Vertices[mesh.Indices[i + 1]].Position, mesh.Vertices[mesh.Indices[i + 2]].Position);
        }
    }

    private static void AssertNear(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < 1e-4f, $"Expected {expected}, got {actual}.");

    [Fact]
    public void A_new_composer_is_empty_until_something_is_added()
    {
        var composer = new MeshComposer();
        Assert.True(composer.IsEmpty);
        Assert.Empty(composer.ToMesh().Vertices);

        composer.Box(Vector3.Zero, Vector3.One);

        Assert.False(composer.IsEmpty);
    }

    [Fact]
    public void Box_has_24_vertices_and_bounds_at_its_corners()
    {
        var mesh = new MeshComposer().Box(new Vector3(0f, 0f, 0f), new Vector3(2f, 1f, 3f)).ToMesh();

        Assert.Equal(24, mesh.Vertices.Length);
        Assert.Equal(36, mesh.Indices.Length);
        var (min, max) = Bounds(mesh);
        AssertNear(Vector3.Zero, min);
        AssertNear(new Vector3(2f, 1f, 3f), max);
    }

    [Fact]
    public void Box_is_moved_by_its_matrix_after_it_is_placed()
    {
        var mesh = new MeshComposer().Box(Vector3.Zero, new Vector3(2f, 1f, 3f), Matrix4x4.CreateTranslation(10f, 0f, 0f)).ToMesh();

        var (min, max) = Bounds(mesh);
        AssertNear(new Vector3(10f, 0f, 0f), min);
        AssertNear(new Vector3(12f, 1f, 3f), max);
    }

    [Fact]
    public void Boxes_tile_their_texture_by_the_metre_when_asked()
    {
        var stretched = new MeshComposer().Box(Vector3.Zero, new Vector3(4f, 4f, 4f)).ToMesh();
        var tiled = new MeshComposer(uvPerMetre: 0.5f).Box(Vector3.Zero, new Vector3(4f, 4f, 4f)).ToMesh();

        Assert.Equal(1f, stretched.Vertices.Max(vertex => vertex.Uv.X));
        Assert.Equal(2f, tiled.Vertices.Max(vertex => vertex.Uv.X));
    }

    [Fact]
    public void Add_places_a_mesh_by_its_matrix()
    {
        var mesh = new MeshComposer().Add(Shapes.Box(Vector3.One), Matrix4x4.CreateTranslation(5f, 0f, 0f)).ToMesh();

        var (min, max) = Bounds(mesh);
        AssertNear(new Vector3(4.5f, -0.5f, -0.5f), min);
        AssertNear(new Vector3(5.5f, 0.5f, 0.5f), max);
    }

    [Fact]
    public void Add_turns_normals_and_tangents_with_the_mesh()
    {
        // A plane faces up with its tangent along x. A quarter turn about z stands it up facing -x, tangent along y.
        var mesh = new MeshComposer().Add(Shapes.Plane(Vector2.One), Matrix4x4.CreateRotationZ(MathF.PI / 2f)).ToMesh();

        AssertNear(-Vector3.UnitX, mesh.Vertices[0].Normal);
        var tangent = mesh.Vertices[0].Tangent;
        AssertNear(Vector3.UnitY, new Vector3(tangent.X, tangent.Y, tangent.Z));
        Assert.Equal(1f, tangent.W);
    }

    [Fact]
    public void Add_keeps_normals_square_to_a_stretched_surface()
    {
        // A slope facing up and along x, stretched four times along x, faces more nearly straight up.
        var slope = Shapes.Plane(Vector2.One);
        var tilted = new MeshComposer().Add(slope, Matrix4x4.CreateRotationZ(MathF.PI / 4f)).ToMesh();
        var mesh = new MeshComposer().Add(tilted, Matrix4x4.CreateScale(4f, 1f, 1f)).ToMesh();

        var expected = Vector3.Normalize(new Vector3(-0.25f, 1f, 0f));
        AssertNear(expected, mesh.Vertices[0].Normal);
    }

    [Fact]
    public void A_second_mesh_keeps_its_own_triangles()
    {
        var mesh = new MeshComposer()
            .Box(Vector3.Zero, Vector3.One)
            .Box(new Vector3(5f, 0f, 0f), new Vector3(6f, 1f, 1f))
            .ToMesh();

        Assert.Equal(48, mesh.Vertices.Length);
        Assert.Equal(72, mesh.Indices.Length);
        Assert.All(Triangles(mesh).Skip(12), triangle => Assert.True(triangle.A.X >= 5f && triangle.B.X >= 5f && triangle.C.X >= 5f));
    }

    [Fact]
    public void Add_refuses_a_matrix_that_flattens_the_mesh()
    {
        var error = Assert.Throws<ArgumentException>(() => new MeshComposer().Add(Shapes.Box(Vector3.One), Matrix4x4.CreateScale(1f, 0f, 1f)));

        Assert.StartsWith("The matrix a mesh is added at must have an inverse; this one flattens the mesh.", error.Message);
    }

    [Fact]
    public void Grid_asks_for_every_corner_and_joins_them_with_two_triangles_a_square()
    {
        var mesh = new MeshComposer()
            .Grid(3, 2, (column, row) => new Vertex(new Vector3(column, 0f, row), Vector3.UnitY, new Vector4(1f, 0f, 0f, 1f), new Vector2(column, row)))
            .ToMesh();

        Assert.Equal(12, mesh.Vertices.Length);
        Assert.Equal(36, mesh.Indices.Length);
        Assert.Equal(new Vector3(3f, 0f, 2f), mesh.Vertices[^1].Position);

        // Each grid gets a patch of the lightmap where no two corners share a texel.
        Assert.Equal(12, mesh.Vertices.Select(vertex => vertex.Uv2).Distinct().Count());
    }

    [Fact]
    public void Wall_with_one_opening_has_no_triangle_inside_it()
    {
        var mesh = new MeshComposer().Wall(Vector3.Zero, new Vector3(4f, 0f, 0f), 3f, 0.2f, new WallOpening(1f, 1f, 0f, 2f)).ToMesh();

        var (min, max) = Bounds(mesh);
        AssertNear(new Vector3(0f, 0f, -0.1f), min);
        AssertNear(new Vector3(4f, 3f, 0.1f), max);
        var front = Triangles(mesh).Where(triangle => triangle.A.Z > 0.09f && triangle.B.Z > 0.09f && triangle.C.Z > 0.09f).ToList();
        Assert.NotEmpty(front);
        Assert.DoesNotContain(front, triangle =>
        {
            var centre = (triangle.A + triangle.B + triangle.C) / 3f;
            return centre.X > 1f && centre.X < 2f && centre.Y < 2f;
        });

        // What's left is the wall's face less the door: 4 x 3 less 1 x 2.
        float area = front.Sum(triangle => Vector3.Cross(triangle.B - triangle.A, triangle.C - triangle.A).Length() * 0.5f);
        Assert.Equal(10f, area, 1e-3f);
    }

    [Fact]
    public void Wall_with_a_window_keeps_the_wall_under_and_over_it()
    {
        var mesh = new MeshComposer().Wall(Vector3.Zero, new Vector3(4f, 0f, 0f), 3f, 0.2f, new WallOpening(1f, 2f, 1f, 2f)).ToMesh();

        var front = Triangles(mesh).Where(triangle => triangle.A.Z > 0.09f && triangle.B.Z > 0.09f && triangle.C.Z > 0.09f).ToList();
        float area = front.Sum(triangle => Vector3.Cross(triangle.B - triangle.A, triangle.C - triangle.A).Length() * 0.5f);
        Assert.Equal(10f, area, 1e-3f);
        Assert.Contains(front, triangle => (triangle.A.Y + triangle.B.Y + triangle.C.Y) / 3f < 1f && triangle.A.X > 0.99f && triangle.A.X < 3.01f);
        Assert.Contains(front, triangle => (triangle.A.Y + triangle.B.Y + triangle.C.Y) / 3f > 2f && triangle.A.X > 0.99f && triangle.A.X < 3.01f);
    }

    [Fact]
    public void Wall_runs_along_its_line_wherever_it_points()
    {
        // From (1, 2, 1) along +z: the wall is 4 long in z, stands on y = 2 and is 0.5 thick in x.
        var mesh = new MeshComposer().Wall(new Vector3(1f, 2f, 1f), new Vector3(1f, 2f, 5f), 3f, 0.5f).ToMesh();

        var (min, max) = Bounds(mesh);
        AssertNear(new Vector3(0.75f, 2f, 1f), min);
        AssertNear(new Vector3(1.25f, 5f, 5f), max);

        // Every face looks outwards: its triangle winds the way its normal points.
        Assert.All(Enumerable.Range(0, mesh.Indices.Length / 3), i =>
        {
            var a = mesh.Vertices[mesh.Indices[i * 3]];
            var b = mesh.Vertices[mesh.Indices[i * 3 + 1]];
            var c = mesh.Vertices[mesh.Indices[i * 3 + 2]];
            Assert.True(Vector3.Dot(Vector3.Cross(b.Position - a.Position, c.Position - a.Position), a.Normal) > 0f);
        });
    }

    [Fact]
    public void Wall_throws_when_its_ends_are_in_one_place()
    {
        var error = Assert.Throws<ArgumentException>(() => new MeshComposer().Wall(Vector3.One, Vector3.One, 3f, 0.2f));

        Assert.StartsWith($"A wall needs two ends apart on the ground, not {Vector3.One} and {Vector3.One}.", error.Message);
    }

    [Fact]
    public void Tube_radius_follows_radii()
    {
        var mesh = new MeshComposer().Tube([Vector3.Zero, Vector3.UnitY], [1f, 0.5f], segments: 8).ToMesh();

        Assert.Equal(18, mesh.Vertices.Length);
        Assert.Equal(48, mesh.Indices.Length);
        Assert.All(mesh.Vertices[..9], vertex =>
        {
            Assert.Equal(0f, vertex.Position.Y, 1e-5f);
            Assert.Equal(1f, new Vector2(vertex.Position.X, vertex.Position.Z).Length(), 1e-5f);
        });
        Assert.All(mesh.Vertices[9..], vertex =>
        {
            Assert.Equal(1f, vertex.Position.Y, 1e-5f);
            Assert.Equal(0.5f, new Vector2(vertex.Position.X, vertex.Position.Z).Length(), 1e-5f);
        });
    }

    [Fact]
    public void Tube_faces_outwards()
    {
        var mesh = new MeshComposer().Tube([Vector3.Zero, Vector3.UnitY, new Vector3(1f, 2f, 0f)], [0.2f, 0.2f, 0.2f], segments: 6, roundEnd: true).ToMesh();

        Assert.All(Triangles(mesh), triangle =>
        {
            var centre = (triangle.A + triangle.B + triangle.C) / 3f;
            var face = Vector3.Cross(triangle.B - triangle.A, triangle.C - triangle.A);

            // The path's nearest point is inside the tube, so a face looking outwards looks away from it.
            Vector3 inside = centre.Y < 1f ? new Vector3(0f, centre.Y, 0f) : Vector3.Lerp(Vector3.UnitY, new Vector3(1f, 2f, 0f), Math.Clamp(centre.Y - 1f, 0f, 1f));
            Assert.True(Vector3.Dot(face, centre - inside) > 0f);
        });
    }

    [Fact]
    public void Tube_with_a_round_end_closes_on_a_point_one_radius_past_it()
    {
        var open = new MeshComposer().Tube([Vector3.Zero, Vector3.UnitY], [1f, 0.5f], segments: 8).ToMesh();
        var closed = new MeshComposer().Tube([Vector3.Zero, Vector3.UnitY], [1f, 0.5f], segments: 8, roundEnd: true).ToMesh();

        Assert.Equal(open.Vertices.Length + 1, closed.Vertices.Length);
        Assert.Equal(open.Indices.Length + 24, closed.Indices.Length);
        AssertNear(new Vector3(0f, 1.5f, 0f), closed.Vertices[^1].Position);
        Assert.All(closed.Indices[^24..].Chunk(3), triangle => Assert.Equal(18u, triangle[2]));
    }

    [Fact]
    public void Tube_throws_when_radii_and_path_differ_in_length()
    {
        var error = Assert.Throws<ArgumentException>(() => new MeshComposer().Tube([Vector3.Zero, Vector3.UnitY], [1f]));

        Assert.StartsWith("A tube needs one radius for each point of its path: it got 1 radii for 2 points.", error.Message);
    }

    [Fact]
    public void Tube_throws_for_a_path_of_one_point()
    {
        var error = Assert.Throws<ArgumentException>(() => new MeshComposer().Tube([Vector3.Zero], [1f]));

        Assert.StartsWith("A tube needs a path of at least two points, not 1.", error.Message);
    }

    [Fact]
    public void Plane_built_on_the_composer_is_the_plane_it_was()
    {
        var mesh = Shapes.Plane(new Vector2(4f, 2f), subdivisions: 3);

        Assert.Equal(16, mesh.Vertices.Length);
        Assert.Equal(54, mesh.Indices.Length);
        var (min, max) = Bounds(mesh);
        Assert.Equal(new Vector3(-2f, 0f, -1f), min);
        Assert.Equal(new Vector3(2f, 0f, 1f), max);
        Assert.Equal(Vector2.One, mesh.Vertices[^1].Uv);
        Assert.Equal(16, mesh.Vertices.Select(vertex => vertex.Uv2).Distinct().Count());
    }

    [Fact]
    public void Add_keeps_a_mesh_with_no_tangents_free_of_NaN()
    {
        var box = Shapes.Box(Vector3.One);
        var bare = box with { Vertices = [.. box.Vertices.Select(vertex => vertex with { Tangent = default })] };

        var mesh = new MeshComposer().Add(bare, Matrix4x4.CreateRotationY(1f)).ToMesh();

        Assert.All(mesh.Vertices, vertex => Assert.Equal(default, vertex.Tangent));
    }

    [Fact]
    public void Tube_refuses_a_path_that_stays_in_one_place()
    {
        var thrown = Assert.Throws<ArgumentException>(() => new MeshComposer().Tube([Vector3.Zero, Vector3.UnitY, Vector3.UnitY], [1f, 1f, 1f]));

        Assert.StartsWith("A tube's path can't stay in one place: points 1 and 2 are the same.", thrown.Message);
    }

    [Fact]
    public void Tube_that_turns_straight_back_has_no_NaN()
    {
        var mesh = new MeshComposer().Tube([Vector3.Zero, Vector3.UnitY, Vector3.Zero], [1f, 1f, 1f], segments: 6).ToMesh();

        Assert.All(mesh.Vertices, vertex => Assert.False(float.IsNaN(vertex.Position.X + vertex.Position.Y + vertex.Position.Z + vertex.Normal.X + vertex.Normal.Y + vertex.Normal.Z)));
    }
}
