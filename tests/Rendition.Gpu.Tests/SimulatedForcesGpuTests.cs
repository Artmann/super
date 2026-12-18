using System.Numerics;
using Super;

namespace Rendition.Gpu.Tests;

// The forces that depend on where a particle is, the floor, and the events that start one pool's particles where
// another's hit or die, stepped on the GPU by the same pools the renderer draws.
public sealed partial class SimulatedParticlesGpuTests
{
    // Half a second: drawn half a tick past the 29th, the pool's last state is at the 30th.
    private const float HalfSecond = 29.5f * Tick;

    private static ParticleEmitter Still(bool simulated, ParticleShapeOf shape)
    {
        var emitter = new ParticleEmitter(256, 5f, 0f);
        return shape(simulated ? emitter.Simulated() : emitter).Burst();
    }

    private delegate ParticleEmitter ParticleShapeOf(ParticleEmitter emitter);

    [Fact]
    public void Attract_pulls_still_particles_straight_at_its_point()
    {
        var point = new Vector3(0f, 4f, 0f);
        var place = Matrix4x4.CreateTranslation(Place);
        using var pools = new Pools(_shared);
        pools.Frame(DrawOf(Still(true, e => e.FromSphere(0.5f)).Attract(point, 8f), place, HalfSecond));
        var starts = Stateless(Still(false, e => e.FromSphere(0.5f)), place, 0f);
        var states = States(pools.State()).Where(s => s.Alive).ToArray();

        // From rest, a steady 8 m/s² for half a second covers 8 × 0.5² / 2 = 1 metre, straight at the point.
        Assert.Equal(256, states.Length);
        foreach (var s in states)
        {
            var start = starts[(int)s.Birth].Position;
            float before = Vector3.Distance(start, Place + point);
            float after = Vector3.Distance(s.Position, Place + point);
            Assert.True(MathF.Abs(before - after - 1f) < 2e-3f, $"Birth {s.Birth} came {before - after} m closer, not 1 m.");
        }

        Assert.Equal(0, pools.Errors);
    }

    [Fact]
    public void A_vortex_turns_particles_round_its_axis()
    {
        var place = Matrix4x4.CreateTranslation(Place);
        using var pools = new Pools(_shared);
        pools.Frame(DrawOf(Still(true, e => e.FromDisc(2f)).Vortex(0.5f), place, HalfSecond));
        var starts = Stateless(Still(false, e => e.FromDisc(2f)), place, 0f);
        var states = States(pools.State()).Where(s => s.Alive).ToArray();

        // Half a turn a second for half a second is a quarter turn round the up axis through the emitter.
        var quarter = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f);
        Assert.Equal(256, states.Length);
        foreach (var s in states)
        {
            var expected = Place + Vector3.Transform(starts[(int)s.Birth].Position - Place, quarter);
            Assert.True(Vector3.Distance(expected, s.Position) < 2e-3f, $"Birth {s.Birth} is at {s.Position}, not {expected}.");
        }

        Assert.Equal(0, pools.Errors);
    }

    [Fact]
    public void Curl_noise_carries_still_particles_off_the_same_way_twice()
    {
        var emitter = Still(true, e => e.FromBox(new Vector3(2f))).CurlNoise(4f, 1f);
        var starts = Stateless(Still(false, e => e.FromBox(new Vector3(2f))), Matrix4x4.Identity, 0f);
        State[] Run()
        {
            using var pools = new Pools(_shared);
            pools.Frame(DrawOf(emitter, Matrix4x4.Identity, HalfSecond));
            Assert.Equal(0, pools.Errors);
            return States(pools.State());
        }

        var first = Run();
        var second = Run();
        var moved = first.Where(s => s.Alive).Select(s => Vector3.Distance(starts[(int)s.Birth].Position, s.Position)).ToArray();

        Assert.Equal(first, second);
        Assert.Equal(256, moved.Length);
        Assert.All(moved, distance => Assert.True(float.IsFinite(distance) && distance < 1f, $"A particle moved {distance} m."));
        Assert.True(moved.Average() > 0.1f, $"The particles moved {moved.Average()} m on average.");
    }

    [Fact]
    public void Falling_particles_never_go_through_the_floor()
    {
        // Thrown up and out from two metres up, over a floor a metre below the emitter.
        var emitter = new ParticleEmitter(256, 3f, 0f).Simulated().Burst().Outward(2f).Velocity(new Vector3(0f, 3f, 0f))
            .Gravity(9.8f).Bounce(-1f, 0.5f, 0.2f);
        var place = Matrix4x4.CreateTranslation(Place);
        float floor = Place.Y - 1f;
        float lowest = float.MaxValue;
        bool bouncedUp = false;
        using var pools = new Pools(_shared);
        for (int tick = 0; tick < 150; tick++)
        {
            pools.Frame(DrawOf(emitter, place, tick * Tick));
            var live = States(pools.State()).Where(s => s.Alive && s.Age > 0f).ToArray();
            lowest = Math.Min(lowest, live.Min(s => s.Position.Y));
            bouncedUp |= live.Any(s => s.Position.Y < floor + 0.2f && s.Velocity.Y > 0.5f);
        }

        Assert.True(lowest >= floor - 1e-4f, $"A particle went down to {lowest}, under the floor at {floor}.");
        Assert.True(bouncedUp, "No particle bounced back up off the floor.");
        Assert.Equal(0, pools.Errors);
    }

    [Fact]
    public void Each_hit_on_the_floor_starts_the_hit_emitters_particles_there()
    {
        // 64 drops fall straight onto a floor a metre down and stop dead, so each hits once.
        var splash = new ParticleEmitter(512, 5f, 0f).Simulated().Burst();
        var drops = new ParticleEmitter(64, 3f, 0f).Simulated().Burst().FromDisc(0.5f).Gravity(9.8f).Bounce(-1f, 0f, 0f).OnHit(splash, 2);
        var place = Matrix4x4.CreateTranslation(Place);
        using var pools = new Pools(_shared);
        for (int tick = 0; tick < 60; tick++)
        {
            pools.Frame(DrawOf(drops, place, tick * Tick));
        }

        var landed = States(pools.State(0)).Where(s => s.Alive).ToArray();
        var splashes = States(pools.State(1)).Where(s => s.Alive).ToArray();
        float floor = Place.Y - 1f;

        Assert.Equal(64, landed.Length);
        Assert.All(landed, s => Assert.True(MathF.Abs(s.Position.Y - floor) < 1e-4f, $"A drop rests at {s.Position.Y}."));
        Assert.Equal(128, splashes.Length);
        foreach (var drop in landed)
        {
            int here = splashes.Count(s => Vector3.Distance(s.Position, drop.Position) < 1e-4f);
            Assert.True(here == 2, $"The drop at {drop.Position} started {here} splashes, not 2.");
        }

        Assert.Equal(0, pools.Errors);
    }

    [Fact]
    public void Each_death_starts_the_death_emitters_particles_where_it_died()
    {
        // 32 sparks fly a metre a second along x for a quarter of a second, then each leaves three embers.
        var embers = new ParticleEmitter(256, 5f, 0f).Simulated().Burst();
        var sparks = new ParticleEmitter(32, 0.25f, 0f).Simulated().Burst().Velocity(Vector3.UnitX).OnDeath(embers, 3);
        var place = Matrix4x4.CreateTranslation(Place);
        using var pools = new Pools(_shared);
        for (int tick = 0; tick < 30; tick++)
        {
            pools.Frame(DrawOf(sparks, place, tick * Tick));
        }

        var alive = States(pools.State(0)).Count(s => s.Alive);
        var left = States(pools.State(1)).Where(s => s.Alive).ToArray();

        Assert.Equal(0, alive);
        Assert.Equal(96, left.Length);
        Assert.All(left, s => Assert.True(MathF.Abs(s.Position.X - (Place.X + 0.25f)) < 1f / 60f + 1e-3f, $"An ember is at {s.Position}."));
        Assert.Equal(0, pools.Errors);
    }
}
