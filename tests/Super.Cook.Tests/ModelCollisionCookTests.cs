using System.Numerics;
using Super.Cook.Models;

namespace Super.Cook.Tests;

public sealed class ModelCollisionCookTests : TempFolders
{
    /// <summary>
    /// A box 2 m wide, 1 m high and 4 m long beside the origin, each side a grid of 10 by 10 squares. Each side has its
    /// own corners and normals, as a model with hard edges has.
    /// </summary>
    private static string Box()
    {
        var lines = new List<string> { "o box" };
        int points = 0;
        void Side(Vector3 corner, Vector3 across, Vector3 along)
        {
            const int cells = 10;
            var normal = Vector3.Normalize(Vector3.Cross(across, along));
            lines.Add(FormattableString.Invariant($"vn {normal.X} {normal.Y} {normal.Z}"));
            int side = lines.Count(line => line.StartsWith("vn", StringComparison.Ordinal));
            for (int row = 0; row <= cells; row++)
            {
                for (int column = 0; column <= cells; column++)
                {
                    var at = corner + (across * column / cells) + (along * row / cells);
                    lines.Add(FormattableString.Invariant($"v {at.X} {at.Y} {at.Z}"));
                }
            }

            for (int row = 0; row < cells; row++)
            {
                for (int column = 0; column < cells; column++)
                {
                    int a = points + (row * (cells + 1)) + column + 1;
                    int c = a + cells + 2;
                    lines.Add($"f {a}//{side} {a + 1}//{side} {c}//{side}");
                    lines.Add($"f {a}//{side} {c}//{side} {c - 1}//{side}");
                }
            }

            points += (cells + 1) * (cells + 1);
        }

        var (x, y, z) = (Vector3.UnitX * 2f, Vector3.UnitY, Vector3.UnitZ * 4f);
        var low = new Vector3(3f, 0f, 0f);
        Side(low + y, z, x);
        Side(low, x, z);
        Side(low, y, x);
        Side(low + z, x, y);
        Side(low, z, y);
        Side(low + x, y, z);
        return string.Join('\n', lines) + "\n";
    }

    private (CookResult Result, MemoryStore Store) Cook(string settings)
    {
        string src = Temp();
        File.WriteAllText(Path.Combine(src, "box.obj"), Box());
        File.WriteAllText(Path.Combine(src, "box.obj.cook.json"), settings);
        var store = new MemoryStore();
        return (new CookPipeline(ModelCookers.All, new CookOptions()).Cook([new FolderRoot(src)], store), store);
    }

    private ModelCollision Collision(string settings, string name = "box.obj#collision")
    {
        var (result, store) = Cook(settings);
        Assert.True(result.Succeeded, string.Join("; ", result.Problems));
        var entry = store.Manifest.Assets[name];
        Assert.Equal(ContentKind.Data, entry.Kind);
        return ModelCollision.Read(store.Get(entry.Hash));
    }

    private static (Vector3 Min, Vector3 Max) Bounds(ModelCollision collision)
    {
        var points = collision.Points.ToArray();
        return (points.Aggregate(Vector3.Min), points.Aggregate(Vector3.Max));
    }

    [Fact]
    public void A_mesh_is_the_model_s_triangles_where_its_settings_put_them()
    {
        var collision = Collision("{ \"targetLength\": 8, \"rotateY\": 90, \"collision\": { \"shape\": \"mesh\" } }");

        Assert.False(collision.IsHull);
        Assert.Equal(3 * 6 * 10 * 10 * 2, collision.Indices.Length);
        // The sides' corners are joined: 8 corners, 9 more along each of the 12 edges and 9 by 9 inside each side.
        Assert.Equal(8 + (12 * 9) + (6 * 9 * 9), collision.Points.Length);
        // Twice the size, turned a quarter, centred and standing on the ground.
        var (min, max) = Bounds(collision);
        Assert.Equal(new Vector3(-4f, 0f, -2f), min, (a, b) => Vector3.Distance(a, b) < 0.001f);
        Assert.Equal(new Vector3(4f, 2f, 2f), max, (a, b) => Vector3.Distance(a, b) < 0.001f);
    }

    [Fact]
    public void A_mesh_s_triangles_face_out()
    {
        var collision = Collision("{ \"collision\": {} }");
        var (points, indices) = (collision.Points.ToArray(), collision.Indices.ToArray());
        var middle = new Vector3(0f, 0.5f, 0f);

        for (int i = 0; i < indices.Length; i += 3)
        {
            var (a, b, c) = (points[indices[i]], points[indices[i + 1]], points[indices[i + 2]]);
            Assert.True(Vector3.Dot(Vector3.Cross(b - a, c - a), a - middle) > 0f, $"The triangle {a}, {b}, {c} faces in.");
        }
    }

    [Fact]
    public void Simplify_leaves_a_closed_mesh_of_fewer_triangles_within_a_cell_of_the_model()
    {
        var collision = Collision("{ \"collision\": { \"simplify\": 0.5 } }");

        Assert.InRange(collision.Indices.Length / 3, 12, 400);
        var (min, max) = Bounds(collision);
        Assert.InRange(Vector3.Distance(min, new Vector3(-1f, 0f, -2f)), 0f, 0.5f);
        Assert.InRange(Vector3.Distance(max, new Vector3(1f, 1f, 2f)), 0f, 0.5f);

        // Closed: every edge has a triangle on each side of it, which go along it in opposite directions.
        var edges = new HashSet<(uint From, uint To)>();
        var indices = collision.Indices.ToArray();
        for (int i = 0; i < indices.Length; i++)
        {
            uint from = indices[i];
            uint to = indices[(i % 3) == 2 ? i - 2 : i + 1];
            edges.Add((from, to));
        }

        Assert.All(edges, edge => Assert.Contains((edge.To, edge.From), edges));
    }

    [Fact]
    public void A_hull_is_the_corners_round_the_model()
    {
        var collision = Collision("{ \"collision\": { \"shape\": \"hull\" } }");

        Assert.True(collision.IsHull);
        Assert.InRange(collision.Points.Length, 8, 40);
        Assert.Equal((new Vector3(-1f, 0f, -2f), new Vector3(1f, 1f, 2f)), Bounds(collision));
    }

    [Fact]
    public void Each_part_has_collision_of_its_own()
    {
        const string settings = "{ \"collision\": { \"shape\": \"hull\" }, \"parts\": { \"big\": { \"targetLength\": 8 }, \"small\": { \"targetLength\": 1 } } }";

        Assert.Equal(4f, Bounds(Collision(settings, "box.obj#big#collision")).Max.Z, 0.001f);
        Assert.Equal(0.5f, Bounds(Collision(settings, "box.obj#small#collision")).Max.Z, 0.001f);
    }

    [Fact]
    public void Asking_for_collision_leaves_the_model_itself_as_it_was()
    {
        var plain = Cook("{}").Store.Manifest;
        var solid = Cook("{ \"collision\": { \"shape\": \"mesh\", \"simplify\": 0.1 } }").Store.Manifest;

        Assert.Equal(["box.obj"], plain.Assets.Keys);
        Assert.Equal(["box.obj", "box.obj#collision"], solid.Assets.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(plain.Assets["box.obj"], solid.Assets["box.obj"]);
    }

    [Theory]
    [InlineData("{ \"shape\": \"box\" }", "collision has an unknown shape 'box'. Use mesh or hull.")]
    [InlineData("{ \"simplify\": -0.5 }", "collision's simplify is -0.5; it must be 0 or more metres.")]
    [InlineData("{ \"shape\": \"hull\", \"simplify\": 0.1 }", "collision's simplify is for a mesh; a hull is always simple.")]
    [InlineData("{ \"simplify\": 100 }", "collision: A collision mesh needs at least one triangle with three different corners.")]
    public void Collision_that_cannot_be_made_fails_the_cook(string collision, string message)
    {
        // At its own origin the whole box is within one cell of 100 m, so nothing is left of it.
        var (result, _) = Cook($"{{ \"keepOrigin\": true, \"collision\": {collision} }}");

        Assert.False(result.Succeeded);
        Assert.Equal(message, Assert.Single(result.Problems, problem => problem.IsError).Message);
    }
}
