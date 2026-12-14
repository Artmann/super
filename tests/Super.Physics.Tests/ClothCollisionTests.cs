using System.Numerics;
using Super.Terrain;

namespace Super.Physics.Tests;

/// <summary>What cloth bumps into: bodies on its layers, height fields and thrown balls, but never triggers.</summary>
public class ClothCollisionTests
{
    private const float Tick = 1f / 60f;

    private const uint Glass = 1u << 3;

    private static readonly Quaternion Flat = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2f);

    private static void Run(Physics physics, int ticks)
    {
        for (int i = 0; i < ticks; i++)
        {
            physics.Step(Tick);
        }
    }

    /// <summary>The lowest point of a loose 1 by 1 metre sheet dropped flat from 2 metres onto a box whose top is at 1 metre.</summary>
    private static float LowestOnBox(Cloth sheet, Collider box, Action<World, Entity> make)
    {
        var world = new World();
        using var physics = new Physics(world);
        var stand = world.Spawn(Transform.At(new Vector3(0f, 0.5f, 0f)), box);
        make(world, stand);

        var dropped = world.Spawn(new Transform(new Vector3(0f, 2f, 0.5f), Flat, Vector3.One), sheet);
        Run(physics, 60);
        return Lowest(physics.Cloth.Points(dropped)).Y;
    }

    private static Vector3 Lowest(ReadOnlySpan<Vector3> points)
    {
        var lowest = points[0];
        foreach (var point in points)
        {
            if (point.Y < lowest.Y)
            {
                lowest = point;
            }
        }

        return lowest;
    }

    private static void Solid(World world, Entity entity) => world.Add(entity, Body.Static);

    private static Cloth Loose() => Cloth.Sheet(1f, 1f, pinned: ClothEdge.None, cellsPerMetre: 8f);

    [Fact]
    public void A_sheet_lands_on_a_body_but_falls_through_a_trigger()
    {
        var box = Collider.Box(new Vector3(4f, 1f, 4f));

        float onBody = LowestOnBox(Loose(), box, Solid);
        float onTrigger = LowestOnBox(Loose(), box, (world, entity) => world.Add(entity, new Trigger()));

        Assert.InRange(onBody, 0.95f, 1.1f);
        Assert.True(onTrigger < 0.5f, $"The sheet should fall through the trigger, but its lowest point stopped at {onTrigger}.");
    }

    [Fact]
    public void A_sheet_falls_through_a_body_on_a_layer_it_leaves_out()
    {
        var glass = Collider.Box(new Vector3(4f, 1f, 4f), layers: Glass);

        float everything = LowestOnBox(Loose(), glass, Solid);
        float notGlass = LowestOnBox(Loose().CollidingWith(Physics.AllLayers & ~Glass), glass, Solid);

        Assert.InRange(everything, 0.95f, 1.1f);
        Assert.True(notGlass < 0.5f, $"The sheet leaves out the glass layer, so it should fall through, but its lowest point stopped at {notGlass}.");
    }

    [Fact]
    public void A_sheet_can_collide_only_with_real_layers()
    {
        var layers = Assert.Throws<ArgumentOutOfRangeException>(() => Loose().CollidingWith(1u << 16));

        Assert.StartsWith("A sheet collides with layers 65536; layers are bits 0 to 15.", layers.Message);
    }

    [Fact]
    public void A_sheet_dropped_on_a_slope_of_ground_lies_along_it()
    {
        var world = new World();
        using var physics = new Physics(world);
        var slope = new Heightfield((x, _) => 0.1f * x, spacing: 1f);
        world.Spawn(Transform.At(Vector3.Zero), Collider.Heightfield(slope, 0, 0, 32), Body.Static);
        var sheet = world.Spawn(new Transform(new Vector3(16f, 3f, 16f), Flat, Vector3.One), Loose());

        Run(physics, 120);

        foreach (var point in physics.Cloth.Points(sheet))
        {
            Assert.InRange(point.Y - (0.1f * point.X), -0.02f, 0.08f);
        }
    }

    [Fact]
    public void A_ball_thrown_at_a_hanging_sheet_slows_down_and_pushes_it_back()
    {
        var world = new World();
        using var physics = new Physics(world);
        var sheet = world.Spawn(Transform.At(new Vector3(0f, 2f, 0f)), Cloth.Sheet(1f, 1f, Fabric.Wool));
        var ball = world.Spawn(
            Transform.At(new Vector3(0f, 1.5f, 1f)),
            Collider.Ball(0.0335f),
            Body.Dynamic(0.058f, gravityScale: 0f, continuous: true));
        physics.Sync();
        physics.Bodies.SetVelocity(ball, new Vector3(0f, 0f, -5f));
        float pushedTo = 0f;

        for (int i = 0; i < 30; i++)
        {
            physics.Step(1f / 30f);
            foreach (var point in physics.Cloth.Points(sheet))
            {
                pushedTo = MathF.Min(pushedTo, point.Z);
            }
        }

        Assert.True(pushedTo < -0.1f, $"The ball should push the sheet back, but it only went to z {pushedTo}.");
        Assert.True(physics.Bodies.Velocity(ball).Z > -2.5f, $"The sheet should take most of the ball's speed, but it still goes {physics.Bodies.Velocity(ball)}.");
    }
}
