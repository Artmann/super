using System.Numerics;
using Super.Terrain;

namespace Super.Physics.Tests;

public class HeightfieldColliderTests
{
    private const float Tick = 1f / 60f;
    private const int Quads = 32;

    private static readonly Heightfield Hills = new((x, z) => (0.25f * x) + (2f * MathF.Sin(z * 0.2f)), spacing: 1f);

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

    private static Entity Ground(World world, Heightfield field, int chunkX, int chunkZ) =>
        Place(world, Vector3.Zero, Collider.Heightfield(field, chunkX, chunkZ, Quads), Body.Static);

    private static Entity Walker(World world, Vector3 position)
    {
        var walker = Place(world, position, Collider.Capsule(1.8f, 0.4f));
        world.Add(walker, new Character());
        return walker;
    }

    /// <summary>Walks for some ticks with gravity, as a game would, carrying on from the last move, and gives the last move.</summary>
    private static CharacterMove Walk(Physics physics, Entity walker, Vector3 velocity, int ticks, CharacterMove move = default)
    {
        var fall = move.Velocity.Y;
        for (int i = 0; i < ticks; i++)
        {
            physics.Step(Tick);
            fall = move.Grounded ? 0f : fall - (9.81f * Tick);
            move = physics.Characters.Move(walker, velocity with { Y = fall }, Tick);
            fall = move.Velocity.Y;
        }

        return move;
    }

    /// <summary>How high the chunk's mesh is at a point: the height of the triangle drawn under it.</summary>
    private static float MeshHeight(Heightfield field, int chunkX, int chunkZ, float x, float z, int quads = Quads)
    {
        var mesh = field.Chunk(chunkX, chunkZ, quads, new Surface(), uvPerMetre: 1f);
        for (int i = 0; i < mesh.Indices.Length; i += 3)
        {
            var a = mesh.Vertices[mesh.Indices[i]].Position;
            var b = mesh.Vertices[mesh.Indices[i + 1]].Position;
            var c = mesh.Vertices[mesh.Indices[i + 2]].Position;
            float area = Cross(b - a, c - a);
            float u = Cross(b - new Vector3(x, 0f, z), c - new Vector3(x, 0f, z)) / area;
            float v = Cross(c - new Vector3(x, 0f, z), a - new Vector3(x, 0f, z)) / area;
            float w = 1f - u - v;
            if (u >= -1e-5f && v >= -1e-5f && w >= -1e-5f)
            {
                return (u * a.Y) + (v * b.Y) + (w * c.Y);
            }
        }

        throw new InvalidOperationException($"No triangle of chunk ({chunkX}, {chunkZ}) lies under ({x}, {z}).");
    }

    private static float Cross(Vector3 a, Vector3 b) => (a.X * b.Z) - (a.Z * b.X);

    private static RayHit? Down(Physics physics, float x, float z) =>
        physics.Queries.Raycast(new Ray(new Vector3(x, 50f, z), -Vector3.UnitY));

    [Fact]
    public void A_ray_down_lands_on_the_ground_height()
    {
        var (world, physics) = Make();
        using var _ = physics;
        var ground = Ground(world, Hills, 0, 0);
        physics.Sync();

        var hit = Down(physics, 10.5f, 7.25f);

        Assert.NotNull(hit);
        Assert.Equal(ground, hit.Value.Entity);
        Assert.Equal(MeshHeight(Hills, 0, 0, 10.5f, 7.25f), hit.Value.Point.Y, 0.01f);
    }

    [Fact]
    public void A_ray_down_lands_on_the_triangle_the_mesh_draws_in_either_half_of_a_square()
    {
        // A checkerboard of heights 0 and 1: the two ways of cutting a square disagree by up to half a metre.
        var checkers = new Heightfield((x, z) => (MathF.Round(x) + MathF.Round(z)) % 2f, spacing: 1f);
        var (world, physics) = Make();
        using var _ = physics;
        Ground(world, checkers, 0, 0);
        physics.Sync();

        foreach (var (x, z) in new[] { (3.2f, 4.6f), (3.6f, 4.2f), (3.1f, 4.4f), (3.8f, 4.9f) })
        {
            var hit = Down(physics, x, z);

            Assert.NotNull(hit);
            Assert.Equal(MeshHeight(checkers, 0, 0, x, z), hit.Value.Point.Y, 0.01f);
        }
    }

    [Fact]
    public void Neighbouring_chunks_leave_no_gap_on_their_shared_edge()
    {
        var (world, physics) = Make();
        using var _ = physics;
        Ground(world, Hills, 0, 0);
        Ground(world, Hills, 1, 0);
        physics.Sync();

        for (float z = 0.5f; z <= 31.5f; z += 1f)
        {
            var hit = Down(physics, 32f, z);

            Assert.True(hit is not null, $"A ray down at x 32, z {z} fell through the seam.");

            // Between samples the edge is straight, as the mesh draws it, so it's the field's height to within its curve.
            Assert.Equal(Hills.Height(32f, z), hit.Value.Point.Y, 0.02f);
            Assert.Equal(MeshHeight(Hills, 0, 0, 32f, z), hit.Value.Point.Y, 0.01f);
        }
    }

    [Fact]
    public void A_character_walks_across_a_chunk_edge_without_dropping()
    {
        var slope = new Heightfield((x, _) => 0.1f * x, spacing: 1f);
        var (world, physics) = Make();
        using var _ = physics;
        Ground(world, slope, 0, 0);
        Ground(world, slope, 1, 0);
        var walker = Walker(world, new Vector3(28f, slope.Height(28f, 16f) + 0.1f, 16f));

        // It starts 0.1 m up, so it lands first, then walks 6 m: from 4 m short of the edge to 2 m past it.
        var move = Walk(physics, walker, Vector3.Zero, 30);
        Assert.True(move.Grounded, "The walker never landed.");
        for (int i = 0; i < 90; i++)
        {
            move = Walk(physics, walker, new Vector3(4f, 0f, 0f), 1, move);
            var at = world.Get<Transform>(walker).Position;

            Assert.True(move.Grounded, $"The walker left the ground on tick {i}, at {at}.");
            Assert.Equal(slope.Height(at.X, at.Z), at.Y, 0.1f);
        }

        Assert.True(world.Get<Transform>(walker).Position.X > 33f, "The walker never crossed the edge at x 32.");
    }

    [Fact]
    public void A_height_field_cannot_be_a_trigger()
    {
        var (world, physics) = Make();
        var ground = Ground(world, Hills, 0, 0);
        world.Add(ground, new Trigger());

        var error = Assert.Throws<InvalidOperationException>(() => physics.Step(Tick));

        Assert.Equal($"A height-field collider can't be a trigger: remove the Trigger from entity {ground.Id}.", error.Message);
    }

    [Fact]
    public void A_height_field_on_a_dynamic_or_kinematic_body_is_refused()
    {
        foreach (var body in new Body?[] { null, Body.Kinematic, Body.Dynamic() })
        {
            var (world, physics) = Make();
            using var _ = physics;
            var ground = Place(world, Vector3.Zero, Collider.Heightfield(Hills, 0, 0, Quads), body);

            var error = Assert.Throws<InvalidOperationException>(() => physics.Step(Tick));

            Assert.Equal($"A height-field collider can only be static: add Body.Static to entity {ground.Id}.", error.Message);
        }
    }

    [Fact]
    public void A_height_field_cannot_be_cast_or_walk()
    {
        var (world, physics) = Make();
        using var _ = physics;
        var ground = Ground(world, Hills, 0, 0);
        world.Add(ground, new Character());

        var cast = Assert.Throws<InvalidOperationException>(() => physics.Queries.ShapeCast(Collider.Heightfield(Hills, 0, 0, Quads), Vector3.Zero, Vector3.UnitX));
        var walk = Assert.Throws<InvalidOperationException>(() => physics.Characters.Move(ground, Vector3.UnitX, Tick));

        Assert.Equal("The ShapeCast shape is a height field; a ShapeCast needs a ball, box, capsule or hull.", cast.Message);
        Assert.Equal($"Entity {ground.Id} has a height-field Collider and a Character; a character needs a capsule, box or ball to walk with.", walk.Message);
    }

    [Fact]
    public void A_chunk_of_one_quad_is_solid_and_ends_at_its_edge()
    {
        var (world, physics) = Make();
        using var _ = physics;
        Place(world, Vector3.Zero, Collider.Heightfield(Hills, 3, 2, 1), Body.Static);
        physics.Sync();

        var inside = Down(physics, 3.4f, 2.7f);

        Assert.NotNull(inside);
        Assert.Equal(MeshHeight(Hills, 3, 2, 3.4f, 2.7f, quads: 1), inside.Value.Point.Y, 0.01f);
        Assert.Null(Down(physics, 4.3f, 2.5f));
        Assert.Null(Down(physics, 3.5f, 3.3f));
    }

    [Fact]
    public void A_scaled_entity_scales_its_height_field()
    {
        var (world, physics) = Make();
        using var _ = physics;
        var ground = Ground(world, Hills, 0, 0);
        world.Get<Transform>(ground).Scale = new Vector3(2f, 3f, 2f);
        physics.Sync();

        var hit = Down(physics, 21f, 14.5f);

        Assert.NotNull(hit);
        Assert.Equal(3f * MeshHeight(Hills, 0, 0, 10.5f, 7.25f), hit.Value.Point.Y, 0.03f);
    }

    [Fact]
    public void A_chunk_with_no_quads_is_refused()
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => Collider.Heightfield(Hills, 0, 0, 0));

        Assert.StartsWith("A height-field chunk needs at least one quad", error.Message);
    }
}
