using System.Numerics;

namespace Super.Physics.Tests;

public class ModelColliderTests
{
    private const float Tick = 1f / 60f;

    /// <summary>Eight steps, each 0.2 m high and 0.3 m deep, rising towards -z from z 0, up to a landing 1.6 m up.</summary>
    private static readonly ModelCollision Stairs = TestShapes.Boxes(
        [.. Enumerable.Range(0, 8).Select(step => (new Vector3(-1f, 0f, -0.3f * (step + 1)), new Vector3(1f, 0.2f * (step + 1), -0.3f * step))),
            (new Vector3(-1f, 0f, -5f), new Vector3(1f, 1.6f, -2.4f))]);

    private static readonly ModelCollision Cube = ModelCollision.Hull(TestShapes.Boxes((new Vector3(-0.5f), new Vector3(0.5f))).Points);

    private static (World World, Physics Physics) Make()
    {
        var world = new World();
        return (world, new Physics(world));
    }

    private static Entity Place(World world, Vector3 position, Collider collider, Body? body = null)
    {
        var entity = world.Create();
        world.Add(entity, Transform.At(position));
        world.Add(entity, collider);
        if (body is { } given)
        {
            world.Add(entity, given);
        }

        return entity;
    }

    private static Entity Floor(World world) =>
        Place(world, new Vector3(0f, -0.5f, 0f), Collider.Box(new Vector3(40f, 1f, 40f)), Body.Static);

    private static Vector3 Walk(World world, Physics physics, Vector3 from, Vector3 velocity, int ticks)
    {
        var walker = Place(world, from, Collider.Capsule(1.8f, 0.3f));
        world.Add(walker, new Character(StepHeight: 0.35f));
        float fall = 0f;
        for (int i = 0; i < ticks; i++)
        {
            physics.Step(Tick);
            var move = physics.Characters.Move(walker, velocity with { Y = fall }, Tick);
            fall = move.Grounded ? 0f : move.Velocity.Y - (9.81f * Tick);
        }

        return world.Get<Transform>(walker).Position;
    }

    [Fact]
    public void A_click_through_an_arch_picks_what_is_behind_and_a_click_on_its_pillar_picks_the_arch()
    {
        var (world, physics) = Make();
        using var _ = physics;
        var arch = Place(world, Vector3.Zero, Collider.Model(TestShapes.Arch), Body.Static);
        var statue = Place(world, new Vector3(0f, 1f, -4f), Collider.Ball(0.5f), Body.Static);
        physics.Sync();
        var camera = new Camera(new Vector3(0f, 1f, 6f), new Vector3(0f, 1f, 0f));
        var screen = new Vector2(800f, 600f);

        var through = physics.Queries.Raycast(camera.Ray(screen / 2f, screen));
        var pillar = physics.Queries.Raycast(camera.Ray(camera.Pixel(new Vector3(1f, 1f, 0.5f), screen)!.Value, screen));

        Assert.Equal(statue, through!.Value.Entity);
        Assert.Equal(arch, pillar!.Value.Entity);
        Assert.Equal(1f, pillar.Value.Point.X, 0.01f);
        Assert.Equal(0.5f, pillar.Value.Point.Z, 0.01f);
    }

    [Fact]
    public void A_mesh_follows_its_entity_s_turn_and_scale()
    {
        var (world, physics) = Make();
        using var _ = physics;
        var arch = Place(world, new Vector3(5f, 0f, 0f), Collider.Model(TestShapes.Arch), Body.Static);
        world.Get<Transform>(arch) = new Transform(new Vector3(5f, 0f, 0f), Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f), new Vector3(2f));
        physics.Sync();

        // Twice the size and turned a quarter, its opening runs along x, 2 m wide, and its face is 1 m from its middle.
        Assert.Null(physics.Queries.Raycast(new Ray(new Vector3(0f, 1f, 0.9f), Vector3.UnitX)));
        var hit = physics.Queries.Raycast(new Ray(new Vector3(0f, 1f, 1.1f), Vector3.UnitX));
        Assert.Equal(arch, hit!.Value.Entity);
        Assert.Equal(4f, hit.Value.Distance, 0.01f);
    }

    [Fact]
    public void Every_query_finds_a_mesh_from_either_side_and_lists_it_once()
    {
        var (world, physics) = Make();
        using var _ = physics;
        var sheet = Place(world, Vector3.Zero, Collider.Model(ModelCollision.Mesh(
            [new(-1f, 0f, -1f), new(-1f, 0f, 1f), new(1f, 0f, 1f), new(1f, 0f, -1f)], [0, 1, 2, 0, 2, 3])), Body.Static);
        var ball = Place(world, Vector3.Zero, Collider.Ball(0.5f), Body.Static);
        physics.Sync();
        var rays = new List<RayHit>();
        var casts = new List<ShapeHit>();
        var overlaps = new List<Entity>();

        foreach (float side in new[] { -1f, 1f })
        {
            // Beside the ball, and right on the diagonal where the two triangles meet.
            var beside = new Vector3(0.8f, 3f * side, 0.8f);
            var towards = new Vector3(0f, -side, 0f);
            physics.Queries.RaycastAll(new Ray(beside, towards), rays);
            physics.Queries.ShapeCastAll(Collider.Ball(0.2f), new Vector3(0f, 3f * side, 0f), towards, casts);
            physics.Queries.Overlap(Collider.Ball(0.2f), new Vector3(0.8f, 0.1f * side, 0.8f), overlaps);

            Assert.Equal(sheet, physics.Queries.Raycast(new Ray(beside, towards))!.Value.Entity);
            Assert.Equal([sheet], rays.Select(hit => hit.Entity));
            Assert.Equal(3f, rays[0].Distance, 0.01f);
            Assert.Equal([ball, sheet], casts.Select(hit => hit.Entity));
            Assert.Equal(2.8f, casts[1].Distance, 0.01f);
            Assert.Equal([sheet], overlaps);
        }
    }

    [Fact]
    public void Hits_at_the_same_distance_come_in_entity_order()
    {
        var (world, physics) = Make();
        using var _ = physics;
        var walls = new List<Entity>();
        var wall = TestShapes.Boxes((new Vector3(-1f, 0f, -1f), new Vector3(1f, 2f, 0f)));
        for (int i = 0; i < 6; i++)
        {
            walls.Add(Place(world, Vector3.Zero, Collider.Model(wall), Body.Static));
        }

        physics.Sync();
        var rays = new List<RayHit>();
        var casts = new List<ShapeHit>();
        physics.Queries.RaycastAll(new Ray(new Vector3(0.2f, 1f, 5f), -Vector3.UnitZ), rays);
        physics.Queries.ShapeCastAll(Collider.Ball(0.2f), new Vector3(0.2f, 1f, 5f), -Vector3.UnitZ, casts);

        Assert.Equal(walls, rays.Select(hit => hit.Entity));
        Assert.Equal(walls, casts.Select(hit => hit.Entity));
    }

    [Fact]
    public void A_character_walks_up_a_model_s_stairs_to_its_landing()
    {
        var (world, physics) = Make();
        using var _ = physics;
        Floor(world);
        Place(world, Vector3.Zero, Collider.Model(Stairs), Body.Static);

        var end = Walk(world, physics, new Vector3(0f, 0f, 1f), new Vector3(0f, 0f, -2f), ticks: 130);

        Assert.InRange(end.Y, 1.58f, 1.65f);
        Assert.InRange(end.Z, -4.6f, -2.7f);
    }

    [Fact]
    public void A_character_slides_along_a_model_s_wall()
    {
        var (world, physics) = Make();
        using var _ = physics;
        Floor(world);
        Place(world, Vector3.Zero, Collider.Model(TestShapes.Boxes((new Vector3(2f, 0f, -20f), new Vector3(2.2f, 3f, 20f)))), Body.Static);

        var end = Walk(world, physics, Vector3.Zero, new Vector3(3f, 0f, -3f), ticks: 120);

        // Two seconds at 3 m/s each way: the wall stops the capsule's 0.3 m radius at x 1.7, and z carries on.
        Assert.InRange(end.X, 1.6f, 1.72f);
        Assert.InRange(end.Z, -6.1f, -5f);
    }

    [Fact]
    public void A_hull_falls_and_comes_to_rest_on_a_mesh()
    {
        var (world, physics) = Make();
        using var _ = physics;
        Place(world, Vector3.Zero, Collider.Model(TestShapes.Boxes((new Vector3(-5f, -1f, -5f), new Vector3(5f, 0f, 5f)))), Body.Static);
        var crate = Place(world, new Vector3(0.3f, 2f, 0.4f), Collider.Model(Cube), Body.Dynamic(mass: 10f));

        for (int i = 0; i < 180; i++)
        {
            physics.Step(Tick);
        }

        Assert.Equal(0.5f, world.Get<Transform>(crate).Position.Y, 0.03f);
        Assert.InRange(physics.Bodies.Velocity(crate).Length(), 0f, 0.02f);
    }

    [Fact]
    public void Hulls_tumbling_down_a_mesh_and_the_rays_at_them_repeat_exactly()
    {
        Assert.Equal(Tumble(), Tumble());
    }

    private static List<string> Tumble()
    {
        var (world, physics) = Make();
        using var _ = physics;
        Floor(world);
        Place(world, Vector3.Zero, Collider.Model(Stairs), Body.Static);
        var crates = new List<Entity>();
        for (int i = 0; i < 12; i++)
        {
            crates.Add(Place(world, new Vector3((i % 3) - 1f, 2.5f + i, -1.2f - (0.1f * i)), Collider.Model(Cube), Body.Dynamic()));
        }

        var states = new List<string>();
        var hits = new List<RayHit>();
        for (int tick = 0; tick < 240; tick++)
        {
            physics.Step(Tick);
            physics.Queries.RaycastAll(new Ray(new Vector3(0f, 0.7f, 6f), -Vector3.UnitZ), hits);
            states.Add(string.Join(' ', crates.Select(crate => world.Get<Transform>(crate)).Cast<object>().Concat(hits.Cast<object>())));
        }

        return states;
    }

    [Fact]
    public void A_mesh_on_a_body_that_moves_is_refused_with_what_to_do()
    {
        foreach (var body in new Body?[] { null, Body.Kinematic, Body.Dynamic() })
        {
            var (world, physics) = Make();
            using var _ = physics;
            var arch = Place(world, Vector3.Zero, Collider.Model(TestShapes.Arch), body);

            var error = Assert.Throws<InvalidOperationException>(() => physics.Step(Tick));

            Assert.Equal($"A mesh collider can only be static: add Body.Static to entity {arch.Id}, or cook the model's collision as a hull, which can move.", error.Message);
        }
    }

    [Fact]
    public void A_mesh_cannot_be_a_trigger_a_cast_or_a_character()
    {
        var (world, physics) = Make();
        using var _ = physics;
        var arch = Place(world, Vector3.Zero, Collider.Model(TestShapes.Arch), Body.Static);
        world.Add(arch, new Character());

        var cast = Assert.Throws<InvalidOperationException>(() => physics.Queries.ShapeCast(Collider.Model(TestShapes.Arch), Vector3.Zero, Vector3.UnitX));
        var walk = Assert.Throws<InvalidOperationException>(() => physics.Characters.Move(arch, Vector3.UnitX, Tick));
        world.Add(arch, new Trigger());
        var trigger = Assert.Throws<InvalidOperationException>(() => physics.Step(Tick));

        Assert.Equal("The ShapeCast shape is a mesh; a ShapeCast needs a ball, box, capsule or hull.", cast.Message);
        Assert.Equal($"Entity {arch.Id} has a mesh Collider and a Character; a character needs a capsule, box or ball to walk with.", walk.Message);
        Assert.Equal($"A mesh collider can't be a trigger: remove the Trigger from entity {arch.Id}.", trigger.Message);
    }

    [Fact]
    public void A_hull_can_be_swept()
    {
        var (world, physics) = Make();
        using var _ = physics;
        var floor = Floor(world);
        physics.Sync();

        var hit = physics.Queries.ShapeCast(Collider.Model(Cube), new Vector3(0f, 5f, 0f), -Vector3.UnitY);

        Assert.Equal(floor, hit!.Value.Entity);
        Assert.Equal(4.5f, hit.Value.Distance, 0.01f);
    }

    [Fact]
    public void Games_side_by_side_share_a_model_s_shape_and_outlive_each_other()
    {
        var (world, physics) = Make();
        using var _ = physics;
        var arch = Place(world, Vector3.Zero, Collider.Model(TestShapes.Arch), Body.Static);
        using (var other = new Physics(world))
        {
            other.Sync();
        }

        world.Get<Transform>(arch).Position = new Vector3(0f, 0f, -3f);
        physics.Sync();

        Assert.Equal(6.5f, physics.Queries.Raycast(new Ray(new Vector3(1f, 1f, 4f), -Vector3.UnitZ))!.Value.Distance, 0.01f);
    }

    [Fact]
    public void Putting_a_collider_on_other_layers_moves_it_there()
    {
        var (world, physics) = Make();
        using var _ = physics;
        var arch = Place(world, Vector3.Zero, Collider.Model(TestShapes.Arch), Body.Static);
        var ray = new Ray(new Vector3(1f, 1f, 4f), -Vector3.UnitZ);
        physics.Sync();

        world.Get<Collider>(arch) = world.Get<Collider>(arch).OnLayers(4);
        physics.Sync();

        Assert.Null(physics.Queries.Raycast(ray, layers: 1));
        Assert.Equal(arch, physics.Queries.Raycast(ray, layers: 4)!.Value.Entity);
    }
}
