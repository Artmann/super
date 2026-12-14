using System.Globalization;
using System.Numerics;

namespace Super.Physics.Tests;

public class ClothTests
{
    private const float Tick = 1f / 60f;

    private static void Run(Physics physics, int ticks)
    {
        for (int i = 0; i < ticks; i++)
        {
            physics.Step(Tick);
        }
    }

    /// <summary>A 1 by 1 metre sheet with 8 cells each way, so 9 points a row and 9 rows.</summary>
    private static Cloth Sheet(ClothEdge pinned = ClothEdge.Top) => Cloth.Sheet(1f, 1f, pinned: pinned, cellsPerMetre: 8f);

    private static Vector3 Point(Physics physics, Entity entity, int column, int row) => physics.Cloth.Points(entity)[(row * 9) + column];

    [Fact]
    public void A_sheet_starts_in_its_rest_pose_below_the_entity()
    {
        var world = new World();
        using var physics = new Physics(world);
        var flag = world.Spawn(Transform.At(new Vector3(0f, 5f, 0f)), Sheet());

        physics.Sync();

        Assert.Equal(81, physics.Cloth.Points(flag).Length);
        AssertNear(new Vector3(-0.5f, 5f, 0f), Point(physics, flag, 0, 0));
        AssertNear(new Vector3(0.5f, 5f, 0f), Point(physics, flag, 8, 0));
        AssertNear(new Vector3(0.5f, 4f, 0f), Point(physics, flag, 8, 8));
    }

    [Fact]
    public void A_sheet_held_flat_by_its_top_edge_swings_down_without_stretching()
    {
        var world = new World();
        using var physics = new Physics(world);

        // Turned a quarter about X, the sheet starts lying flat, reaching back along -Z.
        var flat = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2f);
        var flag = world.Spawn(new Transform(new Vector3(0f, 5f, 0f), flat, Vector3.One), Sheet());
        physics.Sync();
        AssertNear(new Vector3(0f, 5f, -1f), Point(physics, flag, 4, 8));

        // Nothing slows it down yet, so it swings like a pendulum, through hanging straight down, and never stretches.
        float lowest = float.MaxValue;
        float longest = 0f;
        for (int i = 0; i < 600; i++)
        {
            physics.Step(Tick);
            var bottom = Point(physics, flag, 4, 8);
            lowest = MathF.Min(lowest, bottom.Y);
            longest = MathF.Max(longest, Vector3.Distance(Point(physics, flag, 4, 0), bottom));
        }

        Assert.InRange(lowest, 3.98f, 4.03f);
        Assert.InRange(longest, 0.99f, 1.02f);
        AssertNear(new Vector3(-0.5f, 5f, 0f), Point(physics, flag, 0, 0));
        AssertNear(new Vector3(0.5f, 5f, 0f), Point(physics, flag, 8, 0));
    }

    [Fact]
    public void Pinned_points_follow_the_entity_as_it_moves_and_turns()
    {
        using var sheet = new HangingSheet();

        // A quarter turn about Y takes the top edge from along X to along Z: +X ends up at -Z.
        var turned = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f);
        sheet.World.Add(sheet.Flag, new Transform(new Vector3(0.3f, 5f, 0f), turned, Vector3.One));
        sheet.Physics.Step(Tick);

        AssertNear(new Vector3(0.3f, 5f, 0.5f), sheet.Point(0, 0));
        AssertNear(new Vector3(0.3f, 5f, -0.5f), sheet.Point(8, 0));
    }

    [Fact]
    public void The_rest_of_the_sheet_trails_behind_pins_that_jump()
    {
        using var sheet = new HangingSheet();

        sheet.MoveTo(new Vector3(0.3f, 5f, 0f));
        sheet.Physics.Step(Tick);

        var bottom = sheet.Point(4, 8);
        Assert.True(bottom.X is > 0.01f and < 0.15f, $"The bottom of the sheet should have started after the pins, but is at {bottom}.");
    }

    [Fact]
    public void A_long_step_moves_the_pins_there_gradually()
    {
        // A tenth of a second is stepped as six, and the pins go a sixth of the way each time, which leads the cloth
        // along almost as one piece. Six separate steps jump the pins all the way in the first, which flings it. The sheet
        // doesn't resist bending, or a small one moves as a stiff piece either way.
        static Vector3 BottomAfter(int steps)
        {
            using var sheet = new HangingSheet(Fabric.Cotton with { Bend = ClothBend.None });
            sheet.MoveTo(new Vector3(0.3f, 5f, 0f));
            for (int i = 0; i < steps; i++)
            {
                sheet.Physics.Step(0.1f / steps);
            }

            return sheet.Point(4, 8);
        }

        var led = BottomAfter(1);
        var flung = BottomAfter(6);
        Assert.True(Vector3.Distance(led, new Vector3(0.3f, 4f, 0f)) < 0.02f, $"Led along, the bottom should hang below the pins, but is at {led}.");
        Assert.True(Vector3.Distance(flung, new Vector3(0.3f, 4f, 0f)) > 0.05f, $"Jumped, the pins should have set the bottom swinging, but it is at {flung}, and led at {led}.");
    }

    [Fact]
    public void A_parent_carries_the_pins()
    {
        var world = new World();
        using var physics = new Physics(world);
        var pole = world.Spawn(Transform.At(new Vector3(0f, 5f, 0f)));
        var flag = world.Spawn(Transform.At(new Vector3(1f, 0f, 0f)), Sheet(ClothEdge.Left));
        world.Add(flag, new Parent(pole));
        physics.Step(Tick);

        world.Add(pole, Transform.At(new Vector3(0f, 7f, 0f)));
        physics.Step(Tick);

        AssertNear(new Vector3(0.5f, 7f, 0f), Point(physics, flag, 0, 0));
        AssertNear(new Vector3(0.5f, 6f, 0f), Point(physics, flag, 0, 8));
    }

    [Fact]
    public void A_loose_sheet_falls_onto_a_box_and_stops_on_it()
    {
        var world = new World();
        using var physics = new Physics(world);
        world.Spawn(Transform.At(new Vector3(0f, 0.5f, 0f)), Collider.Box(new Vector3(4f, 1f, 4f)), Body.Static);
        var flat = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2f);
        var sheet = world.Spawn(new Transform(new Vector3(0f, 2f, 0.5f), flat, Vector3.One), Sheet(ClothEdge.None));

        Run(physics, 90);

        foreach (var point in physics.Cloth.Points(sheet))
        {
            Assert.InRange(point.Y, 0.95f, 1.1f);
        }
    }

    [Fact]
    public void The_entity_scale_stretches_the_sheet()
    {
        var world = new World();
        using var physics = new Physics(world);
        var flag = world.Spawn(new Transform(Vector3.Zero, Quaternion.Identity, new Vector3(2f, 3f, 1f)), Sheet());

        physics.Sync();

        AssertNear(new Vector3(1f, -3f, 0f), Point(physics, flag, 8, 8));
    }

    [Fact]
    public void Changing_the_cloth_builds_the_sheet_again_and_removing_it_drops_it()
    {
        var world = new World();
        using var physics = new Physics(world);
        var flag = world.Spawn(Transform.At(Vector3.Zero), Sheet());
        physics.Sync();

        world.Add(flag, Cloth.Sheet(2f, 1f, pinned: ClothEdge.Top, cellsPerMetre: 2f));
        physics.Sync();
        Assert.Equal(5 * 3, physics.Cloth.Points(flag).Length);

        world.Remove<Cloth>(flag);
        physics.Sync();
        Assert.True(physics.Cloth.Points(flag).IsEmpty);
    }

    [Fact]
    public void The_same_steps_give_the_same_cloth()
    {
        static Vector3[] Simulate()
        {
            var world = new World();
            using var physics = new Physics(world);
            var flat = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 3f);
            var flag = world.Spawn(new Transform(new Vector3(0f, 5f, 0f), flat, Vector3.One), Sheet(ClothEdge.Left));
            Run(physics, 60);
            return physics.Cloth.Points(flag).ToArray();
        }

        Assert.Equal(Simulate(), Simulate());
    }

    [Fact]
    public void A_sheet_needs_a_size_and_a_detail_it_can_build()
    {
        var width = Assert.Throws<ArgumentOutOfRangeException>(() => Cloth.Sheet(0f, 1f));
        Assert.Contains("width must be a finite number of metres above 0", width.Message);
        var height = Assert.Throws<ArgumentOutOfRangeException>(() => Cloth.Sheet(1f, float.NaN));
        Assert.Contains("height must be a finite number of metres above 0", height.Message);
        var detail = Assert.Throws<ArgumentOutOfRangeException>(() => Cloth.Sheet(10f, 10f, cellsPerMetre: 100f));
        Assert.Contains("has 1002001 points, and 16384 is the most", detail.Message);
    }

    [Fact]
    public void A_too_detailed_sheet_names_its_size_with_points_in_any_culture()
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("sv-SE");
            var detail = Assert.Throws<ArgumentOutOfRangeException>(() => Cloth.Sheet(10.5f, 10f, cellsPerMetre: 100.5f));
            Assert.Contains("A 10.5 by 10 metre sheet with 100.5 cells a metre", detail.Message);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    private static void AssertNear(Vector3 expected, Vector3 actual, float tolerance = 0.01f) =>
        Assert.True(Vector3.Distance(expected, actual) <= tolerance, $"Expected {expected}, got {actual}.");

    /// <summary>A <see cref="Sheet"/> hanging from an entity at (0, 5, 0), stepped once.</summary>
    private sealed class HangingSheet : IDisposable
    {
        public HangingSheet(Fabric? fabric = null)
        {
            Physics = new Physics(World);
            Flag = World.Spawn(Transform.At(new Vector3(0f, 5f, 0f)), Cloth.Sheet(1f, 1f, fabric, cellsPerMetre: 8f));
            Physics.Step(Tick);
        }

        public World World { get; } = new();

        public Physics Physics { get; }

        public Entity Flag { get; }

        public Vector3 Point(int column, int row) => ClothTests.Point(Physics, Flag, column, row);

        public void MoveTo(Vector3 position) => World.Add(Flag, Transform.At(position));

        public void Dispose() => Physics.Dispose();
    }
}
