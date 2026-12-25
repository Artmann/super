using System.Numerics;

namespace Super.Physics.Tests;

/// <summary>
/// Every Physics shares one lock around what joltc shares between them. When another test steps its own Physics at the same
/// moment, the measured thread waits on that lock, and the first wait allocates the lock's wait event. So nothing else
/// may run beside the allocation tests.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class AllocationCollection
{
    public const string Name = "Allocation";
}

[Collection(AllocationCollection.Name)]
[Trait("Speed", "Slow")]
public class AllocationTests
{
    private const float Tick = 1f / 60f;

    private static Entity Place(World world, Vector3 position, Collider collider)
    {
        var entity = world.Create();
        world.Add(entity, Transform.At(position));
        world.Add(entity, collider);
        return entity;
    }

    [Fact]
    public void Stepping_and_querying_a_settled_world_allocates_nothing()
    {
        var world = new World();
        using var physics = new Physics(world);
        var floor = Place(world, new Vector3(0f, -0.5f, 0f), Collider.Box(new Vector3(40f, 1f, 40f)));
        world.Add(floor, Body.Static);
        for (int i = 0; i < 20; i++)
        {
            var box = Place(world, new Vector3(i - 10f, 1f + (i * 0.3f), 0f), Collider.Box(Vector3.One));
            world.Add(box, Body.Dynamic());
        }

        var area = Place(world, Vector3.Zero, Collider.Box(new Vector3(6f)));
        world.Add(area, new Trigger());
        var walker = Place(world, new Vector3(0f, 0f, 5f), Collider.Capsule(1.8f, 0.4f));
        world.Add(walker, new Character());
        // A model's mesh across the rays' way, and a hull resting on the floor.
        var arch = Place(world, new Vector3(0f, 0f, 3f), Collider.Model(TestShapes.Arch));
        world.Add(arch, Body.Static);
        var rock = Place(world, new Vector3(0f, 1f, 8f), Collider.Model(ModelCollision.Hull(TestShapes.Arch.Points)));
        world.Add(rock, Body.Dynamic());
        var rays = new List<RayHit>();
        var casts = new List<ShapeHit>();
        var overlaps = new List<Entity>();
        var ray = new Ray(new Vector3(0f, 1f, 10f), -Vector3.UnitZ);
        var beside = new Ray(new Vector3(-1f, 1f, 6f), -Vector3.UnitZ);

        void Frame()
        {
            physics.Step(Tick);
            physics.Characters.Move(walker, new Vector3(1f, -1f, 0f), Tick);
            physics.Queries.Raycast(ray);
            physics.Queries.RaycastAll(ray, rays);
            physics.Queries.RaycastAll(beside, rays);
            physics.Queries.ShapeCast(Collider.Ball(0.3f), ray.Origin, ray.Direction);
            physics.Queries.ShapeCastAll(Collider.Ball(0.3f), ray.Origin, ray.Direction, casts);
            physics.Queries.Overlap(Collider.Ball(2f), Vector3.Zero, overlaps);
        }

        // Warm up first, so lists have grown and JIT and lazy setup are done.
        for (int i = 0; i < 120; i++)
        {
            Frame();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 60; i++)
        {
            Frame();
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Contains(rays, hit => hit.Entity == arch);
        Assert.Equal(0, allocated);
    }

    /// <summary>
    /// A Physics reserves about 28 MB outside the managed heap. Disposing one used to leave all of it behind, so 200
    /// of them took 5.6 GB, and a test run that made enough ran a Windows machine out of memory.
    /// </summary>
    [Fact]
    public void A_disposed_physics_gives_its_memory_back()
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        process.Refresh();
        long before = process.PrivateMemorySize64;

        for (int i = 0; i < 200; i++)
        {
            var world = new World();
            using var physics = new Physics(world);
            Place(world, Vector3.Zero, Collider.Ball(0.5f));
            physics.Sync();
        }

        process.Refresh();
        long grown = process.PrivateMemorySize64 - before;

        Assert.InRange(grown, long.MinValue, 1024L * 1024 * 1024);
    }
}
