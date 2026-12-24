using System.Numerics;
using Super.Testing;

namespace Super.Tests.Data;

public class ModelCollisionTests
{
    // A square of two triangles, each with corners of its own, as a mesh with hard edges or a seam in its UVs has.
    private static readonly Vector3[] Square =
        [new(0f, 0f, 0f), new(0f, 0f, 1f), new(1f, 0f, 1f), new(0f, 0f, 0f), new(1f, 0f, 1f), new(1f, 0f, 0f)];

    [Fact]
    public void A_mesh_joins_the_points_its_triangles_share()
    {
        var mesh = ModelCollision.Mesh(Square, [0, 1, 2, 3, 4, 5]);

        Assert.False(mesh.IsHull);
        Assert.Equal([new(0f, 0f, 0f), new(0f, 0f, 1f), new(1f, 0f, 1f), new(1f, 0f, 0f)], mesh.Points.ToArray());
        Assert.Equal([0u, 1, 2, 0, 2, 3], mesh.Indices.ToArray());
    }

    [Fact]
    public void A_triangle_with_two_corners_in_one_place_is_dropped()
    {
        var mesh = ModelCollision.Mesh(Square, [0, 3, 2, 0, 1, 2]);

        Assert.Equal(3, mesh.Indices.Length);
    }

    [Fact]
    public void A_mesh_that_is_no_mesh_says_why()
    {
        Assert.Equal("A collision mesh needs three indices for each triangle, not 4 in all.", Assert.Throws<ArgumentException>(() => ModelCollision.Mesh(Square, [0, 1, 2, 3])).Message);
        Assert.Equal("A collision mesh names point 6, but has 6.", Assert.Throws<ArgumentException>(() => ModelCollision.Mesh(Square, [0, 1, 6])).Message);
        Assert.Equal("A collision mesh needs at least one triangle with three different corners.", Assert.Throws<ArgumentException>(() => ModelCollision.Mesh(Square, [0, 3, 1])).Message);
        Assert.StartsWith("Collision has a point at <NaN", Assert.Throws<ArgumentException>(() => ModelCollision.Mesh([new(float.NaN, 0f, 0f)], [0, 0, 0])).Message);
    }

    [Fact]
    public void A_hull_keeps_a_box_s_corners_and_none_of_the_points_inside()
    {
        var points = new List<Vector3>();
        for (int i = 0; i < 1000; i++)
        {
            points.Add(new Vector3(i % 10, i / 10 % 10, i / 100) * 0.1f);
        }

        var hull = ModelCollision.Hull([.. points]);

        Assert.True(hull.IsHull);
        Assert.Contains(points[^1], hull.Points.ToArray());
        Assert.Contains(Vector3.Zero, hull.Points.ToArray());
        Assert.All(hull.Points.ToArray(), point => Assert.True(new[] { point.X, point.Y, point.Z }.Any(side => side is 0f or > 0.89f), $"{point} is inside the box."));
    }

    [Fact]
    public void A_round_hull_keeps_few_points_and_nearly_all_of_its_size()
    {
        var points = new List<Vector3>();
        for (int ring = 0; ring <= 60; ring++)
        {
            for (int around = 0; around < 120; around++)
            {
                var (up, turn) = (ring * MathF.PI / 60f, around * MathF.PI / 60f);
                points.Add(new Vector3(MathF.Sin(up) * MathF.Cos(turn), MathF.Cos(up), MathF.Sin(up) * MathF.Sin(turn)));
            }
        }

        var hull = ModelCollision.Hull([.. points]).Points.ToArray();

        Assert.InRange(hull.Length, 100, ModelCollision.MostHullPoints);
        // In each direction the hull reaches as far as its furthest point does.
        Assert.All(points, direction => Assert.InRange(hull.Max(point => Vector3.Dot(point, direction)), 0.97f, 1.001f));
    }

    [Fact]
    public void A_flat_hull_is_refused()
    {
        Vector3[] tilted = [.. Square.Select(point => point with { Y = (point.X * 0.5f) + (point.Z * 0.25f) })];

        foreach (var flat in new[] { Square, tilted, [Vector3.One, Vector3.One, Vector3.One, Vector3.One], [Vector3.Zero, Vector3.One, Vector3.One * 2f, Vector3.One * 3f] })
        {
            var error = Assert.Throws<ArgumentException>(() => ModelCollision.Hull(flat));

            Assert.Equal("A collision hull needs points that aren't all in one plane, and at least 1 mm of thickness.", error.Message);
        }
    }

    [Fact]
    public void A_model_s_collision_is_read_by_the_model_s_name_and_only_once()
    {
        var files = new MemoryContent();
        files.AddModel("props/stairs.glb", ModelCollision.Mesh(Square, [0, 1, 2, 3, 4, 5]));
        var content = new Content(files);

        var collision = content.Models.Collision("props/stairs.glb");

        Assert.Equal([new(0f, 0f, 0f), new(0f, 0f, 1f), new(1f, 0f, 1f), new(1f, 0f, 0f)], collision.Points.ToArray());
        Assert.Equal([0u, 1, 2, 0, 2, 3], collision.Indices.ToArray());
        Assert.Same(collision, content.Models.Collision("props/stairs.glb"));
    }

    [Fact]
    public void A_model_without_collision_says_which_setting_gives_it_some()
    {
        var files = new MemoryContent();
        files.AddModel("props/firs.glb#tall");
        var content = new Content(files);

        var without = Assert.Throws<ContentException>(() => content.Models.Collision("props/firs.glb#tall"));
        var missing = Assert.Throws<ContentException>(() => content.Models.Collision("props/fir.glb"));

        Assert.Contains("props/firs.glb#tall was cooked without collision. Add \"collision\": { \"shape\": \"mesh\" } to its sidecar, props/firs.glb.cook.json.", without.Message);
        Assert.Contains("props/fir.glb isn't in the cooked content.", missing.Message);
    }

    [Fact]
    public void Damaged_collision_is_refused()
    {
        byte[] bytes = ModelCollision.Mesh(Square, [0, 1, 2]).ToBytes();
        byte[] newer = [.. bytes];
        newer[4]++;

        Assert.Equal("it's damaged. Cook it again.", Assert.Throws<InvalidDataException>(() => ModelCollision.Read(bytes.AsSpan(0, bytes.Length - 1))).Message);
        Assert.Equal("it isn't collision this version of Super cooked. Cook it again.", Assert.Throws<InvalidDataException>(() => ModelCollision.Read(newer)).Message);
    }
}
