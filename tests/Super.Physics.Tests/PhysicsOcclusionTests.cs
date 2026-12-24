using System.Numerics;

namespace Super.Physics.Tests;

/// <summary>
/// The listener is at the origin, 1.5 m up, and the sounds are 10 m ahead (−Z). A wall stands half way, 4 m wide or
/// less, on its own layer. The outer rays aim 0.5 m to each side, so they cross the wall 0.25 m off the middle.
/// </summary>
public class PhysicsOcclusionTests
{
    private const uint Walls = 1 << 3;
    private const uint Monsters = 1 << 4;
    private static readonly Vector3 Ear = new(0f, 1.5f, 0f);

    private static float Heard(Vector3 source, params (Vector3 At, Collider Shape)[] colliders)
    {
        var world = new World();
        using var physics = new Physics(world);
        foreach (var (at, shape) in colliders)
        {
            world.Spawn(Transform.At(at), shape);
        }

        physics.Sync();
        return new PhysicsOcclusion(physics, Walls).Occlusion(Ear, source);
    }

    [Fact]
    public void A_sound_with_nothing_in_the_way_is_clear()
    {
        Assert.Equal(0f, Heard(new Vector3(0f, 1.5f, -10f), (new Vector3(5f, 1.5f, -5f), Collider.Box(new Vector3(4f, 3f, 0.2f), layers: Walls))));
    }

    [Fact]
    public void A_sound_behind_a_wall_is_fully_blocked()
    {
        Assert.Equal(1f, Heard(new Vector3(0f, 1.5f, -10f), (new Vector3(0f, 1.5f, -5f), Collider.Box(new Vector3(4f, 3f, 0.2f), layers: Walls))));
    }

    [Fact]
    public void A_sound_half_behind_a_corner_is_partly_blocked()
    {
        // The wall reaches from x = 0.1 on, so it stops the right ray only.
        Assert.Equal(1f / 3f, Heard(new Vector3(0f, 1.5f, -10f), (new Vector3(2.1f, 1.5f, -5f), Collider.Box(new Vector3(4f, 3f, 0.2f), layers: Walls))), 1e-6f);
    }

    [Fact]
    public void Colliders_on_other_layers_do_not_block()
    {
        Assert.Equal(0f, Heard(new Vector3(0f, 1.5f, -10f), (new Vector3(0f, 1.5f, -10f), Collider.Ball(1f, layers: Monsters))));
    }

    [Fact]
    public void The_floor_a_sound_lies_on_does_not_block_it()
    {
        Assert.Equal(0f, Heard(new Vector3(0f, 0f, -10f), (new Vector3(0f, -0.5f, 0f), Collider.Box(new Vector3(50f, 1f, 50f), layers: Walls))));
    }

    [Fact]
    public void A_sound_at_the_listener_is_clear()
    {
        Assert.Equal(0f, Heard(Ear, (new Vector3(5f, 1.5f, -5f), Collider.Box(new Vector3(4f, 3f, 0.2f), layers: Walls))));
    }
}
