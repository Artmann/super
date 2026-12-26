using System.Numerics;

namespace Super.Physics.Tests;

public class CameraObstaclesTests
{
    private static readonly Ray Back = new(new Vector3(0f, 1f, 0f), Vector3.UnitZ);

    private static (World World, Physics Physics, ICameraObstacles Obstacles) Make()
    {
        var world = new World();
        var physics = new Physics(world);
        return (world, physics, new PhysicsCameraObstacles(physics, world));
    }

    /// <summary>A wall across the arm whose near face is <paramref name="metres"/> behind the arm's start.</summary>
    private static Entity Wall(World world, float metres)
    {
        var wall = world.Create();
        world.Add(wall, Transform.At(new Vector3(0f, 1f, metres + 0.5f)));
        world.Add(wall, Collider.Box(new Vector3(10f, 4f, 1f)));
        return wall;
    }

    [Fact]
    public void A_wall_two_metres_behind_stops_the_camera_a_ball_short_of_it()
    {
        var (world, physics, obstacles) = Make();
        using var _ = physics;
        Wall(world, 2f);
        physics.Sync();

        float? blocked = obstacles.Distance(Back, 6f);

        // The camera is a ball 0.3 m round, so its middle stops that far from the wall's face.
        Assert.NotNull(blocked);
        Assert.Equal(1.7f, blocked.Value, 0.05f);
    }

    [Fact]
    public void Nothing_in_the_way_gives_null()
    {
        var (world, physics, obstacles) = Make();
        using var _ = physics;
        Wall(world, 8f);
        physics.Sync();

        Assert.Null(obstacles.Distance(Back, 6f));
    }

    [Fact]
    public void A_crate_that_can_be_pushed_and_a_character_are_not_in_the_way_but_the_wall_behind_them_is()
    {
        var (world, physics, obstacles) = Make();
        using var _ = physics;
        var crate = Wall(world, 1f);
        world.Add(crate, Body.Dynamic());
        var guard = Wall(world, 2.5f);
        world.Add(guard, new Character());
        var wall = Wall(world, 4f);
        world.Add(wall, Body.Static);
        physics.Sync();

        float? blocked = obstacles.Distance(Back, 6f);

        Assert.NotNull(blocked);
        Assert.Equal(3.7f, blocked.Value, 0.05f);
    }
}
