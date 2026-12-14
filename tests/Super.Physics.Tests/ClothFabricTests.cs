using System.Numerics;
using Super.Testing;

namespace Super.Physics.Tests;

/// <summary>Fabrics, the air and how a sheet is drawn.</summary>
public class ClothFabricTests
{
    private const float Tick = 1f / 60f;

    private static readonly Vector3 Top = new(0f, 5f, 0f);

    private static void Run(Physics physics, int ticks)
    {
        for (int i = 0; i < ticks; i++)
        {
            physics.Step(Tick);
        }
    }

    /// <summary>A 1 by 1 metre sheet of this fabric with 8 cells each way, so 9 points a row and 9 rows.</summary>
    private static Cloth Sheet(Fabric fabric, ClothEdge pinned = ClothEdge.Top) => Cloth.Sheet(1f, 1f, fabric, pinned, cellsPerMetre: 8f);

    private static Vector3 Point(Physics physics, Entity entity, int column, int row) => physics.Cloth.Points(entity)[(row * 9) + column];

    /// <summary>Where the middle of the bottom edge is after hanging in a steady wind for two seconds.</summary>
    private static Vector3 BottomInWind(Fabric fabric, Vector3 direction)
    {
        var world = new World();
        world.Spawn(new Wind(direction, Strength: 0.35f, Gustiness: 0f));
        using var physics = new Physics(world);
        var flag = world.Spawn(Transform.At(Top), Sheet(fabric));
        Run(physics, 120);
        return Point(physics, flag, 4, 8);
    }

    [Fact]
    public void Wind_blows_a_sheet_downwind()
    {
        var bottom = BottomInWind(Fabric.Cotton, new Vector3(0f, 0f, -1f));

        Assert.True(bottom.Z < -0.2f, $"The wind blows toward -Z, so the bottom should have gone that way, but is at {bottom}.");
    }

    /// <summary>
    /// How far, in degrees from hanging straight down, a steady wind toward +Z lifts the middle of the bottom edge, on
    /// average over the third second. A sheet flaps even in a steady wind, so one moment says little.
    /// </summary>
    private static float LeanInWind(Fabric fabric)
    {
        var world = new World();
        world.Spawn(new Wind(Vector3.UnitZ, Strength: 0.35f, Gustiness: 0f));
        using var physics = new Physics(world);
        var flag = world.Spawn(Transform.At(Top), Sheet(fabric));
        Run(physics, 120);
        float lean = 0f;
        for (int i = 0; i < 60; i++)
        {
            physics.Step(Tick);
            var bottom = Point(physics, flag, 4, 8);
            lean += MathF.Atan2(bottom.Z - Top.Z, Top.Y - bottom.Y) * (180f / MathF.PI) / 60f;
        }

        return lean;
    }

    [Fact]
    public void Silk_blows_further_than_leather_in_the_same_wind()
    {
        float silk = LeanInWind(Fabric.Silk);
        float leather = LeanInWind(Fabric.Leather);

        Assert.True(silk > leather + 10f, $"Silk should fly further than leather, but silk leans {silk} degrees and leather {leather}.");
    }

    /// <summary>
    /// How far a weightless loose sheet, turned <paramref name="slant"/> radians about X from facing the wind, drifts
    /// down, across the wind toward +Z, in half a second.
    /// </summary>
    private static float DriftAcrossWind(float slant, float lift)
    {
        var world = new World();
        world.Spawn(new Wind(Vector3.UnitZ, Strength: 0.35f, Gustiness: 0f));
        using var physics = new Physics(world);
        var fabric = Fabric.Cotton with { Lift = lift, GravityFactor = 0f };
        var turned = Quaternion.CreateFromAxisAngle(Vector3.UnitX, slant);
        var sheet = world.Spawn(new Transform(Top, turned, Vector3.One), Sheet(fabric, ClothEdge.None));
        physics.Sync();
        float before = Middle(physics.Cloth.Points(sheet)).Y;
        Run(physics, 30);
        return before - Middle(physics.Cloth.Points(sheet)).Y;
    }

    private static Vector3 Middle(ReadOnlySpan<Vector3> points)
    {
        var sum = Vector3.Zero;
        foreach (var point in points)
        {
            sum += point;
        }

        return sum / points.Length;
    }

    [Fact]
    public void Lift_carries_a_slanted_sheet_across_the_wind_but_not_one_facing_it()
    {
        // Turned 30 degrees about X, the sheet faces the wind a little downward, so the air lifts it down.
        float slantedWithLift = DriftAcrossWind(MathF.PI / 6f, 2f);
        float slantedWithout = DriftAcrossWind(MathF.PI / 6f, 0f);
        float facingWithLift = DriftAcrossWind(0f, 2f);

        Assert.True(slantedWithLift > slantedWithout + 0.05f, $"Lift should carry the slanted sheet further across the wind: {slantedWithLift} m with it, {slantedWithout} m without.");
        Assert.InRange(facingWithLift, -0.01f, 0.01f);
    }

    [Fact]
    public void Still_air_slows_a_swinging_sheet()
    {
        // A sheet let go from a slant swings; one that the air pushes on loses its swing sooner.
        static float Swing(float drag)
        {
            var world = new World();
            using var physics = new Physics(world);
            var slant = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 3f);
            var fabric = Fabric.Cotton with { Drag = drag, LinearDamping = 0f, AllowSleeping = false };
            var flag = world.Spawn(new Transform(Top, slant, Vector3.One), Sheet(fabric));
            physics.Sync();
            float travelled = 0f;
            for (int i = 0; i < 180; i++)
            {
                var before = Point(physics, flag, 4, 8);
                physics.Step(Tick);
                if (i >= 120)
                {
                    travelled += Vector3.Distance(before, Point(physics, flag, 4, 8));
                }
            }

            return travelled;
        }

        float withAir = Swing(1f);
        float withoutAir = Swing(0f);

        Assert.True(withAir < withoutAir * 0.5f, $"In its third second, the sheet moved {withAir} m with air and {withoutAir} m without.");
    }

    [Fact]
    public void A_sheet_pinned_by_its_top_corners_sags_between_them()
    {
        var world = new World();
        using var physics = new Physics(world);
        var sheet = world.Spawn(Transform.At(Top), Sheet(Fabric.Rubber, ClothEdge.TopCorners));
        Run(physics, 60);

        Assert.True(Vector3.Distance(new Vector3(-0.5f, 5f, 0f), Point(physics, sheet, 0, 0)) < 0.01f);
        Assert.True(Vector3.Distance(new Vector3(0.5f, 5f, 0f), Point(physics, sheet, 8, 0)) < 0.01f);
        var middle = Point(physics, sheet, 4, 0);
        // A sheet sewn on along its whole top edge holds that edge at 5 m.
        Assert.True(middle.Y < 4.995f, $"The middle of the top edge should sag, but is at {middle}.");
    }

    [Fact]
    public void A_still_set_holds_its_sheets_where_they_are()
    {
        // The wind would wake the sheet if the set stepped it, and the falling box keeps the rest of the world stepping.
        var world = new World();
        world.Spawn(new Wind(Vector3.UnitZ, Strength: 0.35f));
        world.Spawn(Transform.At(new Vector3(10f, 50f, 0f)), Collider.Box(Vector3.One), Body.Dynamic());
        using var physics = new Physics(world);
        var slant = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 3f);
        var flag = world.Spawn(new Transform(Top, slant, Vector3.One), Sheet(Fabric.Cotton));
        physics.Step(Tick);
        var held = physics.Cloth.Points(flag).ToArray();

        physics.Cloth.Set.Still = true;
        Run(physics, 30);
        Assert.Equal(held, physics.Cloth.Points(flag).ToArray());

        // It carries on from where it was held, rather than jumping to where it would have swung.
        physics.Cloth.Set.Still = false;
        physics.Step(Tick);
        var woken = physics.Cloth.Points(flag).ToArray();
        float jump = held.Zip(woken, Vector3.Distance).Max();
        Assert.InRange(jump, 1e-4f, 0.05f);
    }

    [Fact]
    public void A_fabric_out_of_range_is_explained()
    {
        var mass = Assert.Throws<ArgumentOutOfRangeException>(() => Cloth.Sheet(1f, 1f, Fabric.Cotton with { MassPerSquareMetre = 0f }));
        Assert.StartsWith("A fabric's MassPerSquareMetre must be a finite number above 0.", mass.Message);
        var slack = Assert.Throws<ArgumentOutOfRangeException>(() => Cloth.Sheet(1f, 1f, Fabric.Cotton with { TetherSlack = 0.5f }));
        Assert.StartsWith("A fabric's TetherSlack must be a finite number, 1 or more.", slack.Message);
        var drag = Assert.Throws<ArgumentOutOfRangeException>(() => Cloth.Sheet(1f, 1f, Fabric.Cotton with { Drag = float.NaN }));
        Assert.StartsWith("A fabric's Drag must be a finite number, 0 or more.", drag.Message);
        var lift = Assert.Throws<ArgumentOutOfRangeException>(() => Cloth.Sheet(1f, 1f, Fabric.Cotton with { Lift = -1f }));
        Assert.StartsWith("A fabric's Lift must be a finite number, 0 or more.", lift.Message);
        var bounce = Assert.Throws<ArgumentOutOfRangeException>(() => Cloth.Sheet(1f, 1f, Fabric.Cotton with { Restitution = 2f }));
        Assert.StartsWith("A fabric's Restitution must be from 0 to 1.", bounce.Message);
        var iterations = Assert.Throws<ArgumentOutOfRangeException>(() => Cloth.Sheet(1f, 1f, Fabric.Cotton with { Iterations = 0 }));
        Assert.StartsWith("A fabric's Iterations must be 1 or more.", iterations.Message);
        var bend = Assert.Throws<ArgumentOutOfRangeException>(() => Cloth.Sheet(1f, 1f, Fabric.Cotton with { Bend = (ClothBend)7 }));
        Assert.StartsWith("A fabric's Bend must be None, Distance or Angle.", bend.Message);
    }

    [Fact]
    public void A_drawn_sheet_has_a_front_facing_out_and_a_back_facing_in()
    {
        // A 1 by 1 metre sheet with 2 cells each way: 9 points, drawn as 9 front vertices and 9 back ones.
        var cloth = Cloth.Sheet(1f, 1f, cellsPerMetre: 2f);
        var dynamic = new Content(new MemoryContent()).Models.DynamicMesh(new Surface());
        var mesh = new ClothMesh(cloth, new ClothLook(new Surface()), dynamic, null);
        mesh.Rest(Matrix4x4.CreateTranslation(Top));
        mesh.Write();

        var vertices = dynamic.Vertices;
        var indices = dynamic.Indices;
        Assert.Equal(18, vertices.Length);
        Assert.Equal(8 * 3 * 2, indices.Length);

        // The top left point is at the entity, less half the width, with the texture's top left corner.
        Assert.Equal(new Vector3(-0.5f, 5f, 0f), vertices[0].Position);
        Assert.Equal(Vector2.Zero, vertices[0].Uv);
        Assert.Equal(Vector2.One, vertices[8].Uv);
        Assert.Equal(new Vector3(0.5f, 4f, 0f), vertices[8].Position);
        Assert.Equal(Vector3.UnitZ, vertices[4].Normal);
        Assert.Equal(-Vector3.UnitZ, vertices[9 + 4].Normal);

        // Each half's triangles wind so they face the way their normals point.
        AssertTrianglesFaceTheirNormals(vertices, indices);
    }

    [Fact]
    public void A_thick_sheet_draws_its_sides_apart_with_a_rim_round_the_edge()
    {
        // The same 2 by 2 cell sheet, 10 cm thick: 8 points round its edge, each drawn on the front and back of the rim.
        var cloth = Cloth.Sheet(1f, 1f, cellsPerMetre: 2f);
        var dynamic = new Content(new MemoryContent()).Models.DynamicMesh(new Surface());
        var mesh = new ClothMesh(cloth, new ClothLook(new Surface()) { Thickness = 0.1f }, dynamic, null);
        mesh.Rest(Matrix4x4.CreateTranslation(Top));
        mesh.Write();

        var vertices = dynamic.Vertices;
        var indices = dynamic.Indices;
        Assert.Equal(18 + 16, vertices.Length);
        Assert.Equal((8 * 3 * 2) + (8 * 6), indices.Length);

        // The middle point's front is 5 cm in front of the cloth and its back 5 cm behind.
        AssertNear(new Vector3(0f, 4.5f, 0.05f), vertices[4].Position);
        AssertNear(new Vector3(0f, 4.5f, -0.05f), vertices[9 + 4].Position);

        // The rim starts at the top left corner and runs along the top, so its second point, the top middle, faces up.
        AssertNear(new Vector3(0f, 5f, 0.05f), vertices[18 + 1].Position);
        AssertNear(new Vector3(0f, 5f, -0.05f), vertices[18 + 8 + 1].Position);
        AssertNear(Vector3.UnitY, vertices[18 + 1].Normal);
        AssertTrianglesFaceTheirNormals(vertices, indices);
    }

    [Fact]
    public void A_rope_runs_round_each_roped_edge_of_the_sheet()
    {
        // Rope along the left and right edges of the 2 by 2 cell sheet: 3 points down each, a ring of 9 vertices at each.
        var cloth = Cloth.Sheet(1f, 1f, cellsPerMetre: 2f);
        var models = new Content(new MemoryContent()).Models;
        var rope = new ClothRopeMesh(cloth, new ClothRope(ClothEdge.Left | ClothEdge.Right, 0.02f, new Surface()), models.DynamicMesh(new Surface()));
        var mesh = new ClothMesh(cloth, new ClothLook(new Surface()), models.DynamicMesh(new Surface()), rope);
        mesh.Rest(Matrix4x4.CreateTranslation(Top));
        mesh.Write();

        var vertices = rope.Dynamic.Vertices;
        Assert.Equal(2 * 3 * 9, vertices.Length);
        Assert.Equal(2 * 2 * 8 * 6, rope.Dynamic.Indices.Length);

        // The first edge is the left one, down x = -0.5, and the second the right one, down x = 0.5.
        for (int v = 0; v < vertices.Length; v++)
        {
            int ring = v / 9;
            var middle = new Vector3(ring < 3 ? -0.5f : 0.5f, 5f - (0.5f * (ring % 3)), 0f);
            Assert.Equal(0.02f, Vector3.Distance(middle, vertices[v].Position), 4);
        }

        // Each ring's texture runs once round, and along the rope a unit for each turn's length.
        Assert.Equal(0f, vertices[0].Uv.X);
        Assert.Equal(1f, vertices[8].Uv.X);
        Assert.Equal(0.5f / (2f * MathF.PI * 0.02f), vertices[9].Uv.Y, 3);
        AssertTrianglesFaceTheirNormals(vertices, rope.Dynamic.Indices);
    }

    [Fact]
    public void A_look_out_of_range_is_explained()
    {
        var thickness = Assert.Throws<ArgumentOutOfRangeException>(() => new ClothLook(new Surface()) { Thickness = -0.01f });
        Assert.StartsWith("A cloth's drawn thickness must be a finite number of metres, 0 or more.", thickness.Message);
        var radius = Assert.Throws<ArgumentOutOfRangeException>(() => new ClothRope(ClothEdge.Left, 0f, new Surface()));
        Assert.StartsWith("A cloth rope's radius must be a finite number of metres above 0.", radius.Message);
    }

    private static void AssertTrianglesFaceTheirNormals(ReadOnlySpan<Rendition.Vertex> vertices, ReadOnlySpan<uint> indices)
    {
        for (int t = 0; t < indices.Length; t += 3)
        {
            var a = vertices[(int)indices[t]];
            var facing = Vector3.Cross(vertices[(int)indices[t + 1]].Position - a.Position, vertices[(int)indices[t + 2]].Position - a.Position);
            Assert.True(Vector3.Dot(facing, a.Normal) > 0f, $"Triangle {t / 3} faces {facing}, but its normal is {a.Normal}.");
        }
    }

    private static void AssertNear(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < 1e-4f, $"Expected {expected}, got {actual}.");
}
