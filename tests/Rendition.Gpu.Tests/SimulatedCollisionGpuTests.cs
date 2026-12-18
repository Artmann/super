using System.Numerics;
using System.Runtime.InteropServices;
using Rendition.Gpu;
using Rendition.Passes;
using Super;

namespace Rendition.Gpu.Tests;

// Simulated particles running into the scene's depth and normals, as the renderer hands them over after the opaque
// passes. The scene here is a level floor a metre under the emitter, seen straight down by an orthographic camera.
public sealed partial class SimulatedParticlesGpuTests
{
    private static ParticleEmitter Thrown(float bounce, ParticleHit onHit) =>
        new ParticleEmitter(256, 3f, 0f).Simulated().Burst().Outward(2f).Velocity(new Vector3(0f, 3f, 0f))
            .Gravity(9.8f).Collide(bounce, 0.2f, onHit);

    [Fact]
    public void Collide_bounces_particles_off_the_scene_it_is_given()
    {
        using var pools = new Pools(_shared);
        using var scene = new FloorScene(pools, Place.Y - 1f);
        float lowest = float.MaxValue;
        bool bouncedUp = false;
        for (int tick = 0; tick < 150; tick++)
        {
            pools.Frame(DrawOf(Thrown(0.5f, ParticleHit.Bounce), Matrix4x4.CreateTranslation(Place), tick * Tick));
            var live = States(pools.State()).Where(s => s.Alive && s.Age > 0f).ToArray();
            if (live.Length == 0)
            {
                continue;
            }

            lowest = Math.Min(lowest, live.Min(s => s.Position.Y));
            bouncedUp |= live.Any(s => s.Position.Y < scene.Floor + 0.2f && s.Velocity.Y > 0.5f);
        }

        Assert.True(lowest >= scene.Floor - 1e-3f, $"A particle went down to {lowest}, under the scene's floor at {scene.Floor}.");
        Assert.True(bouncedUp, "No particle bounced back up off the scene.");
        Assert.Equal(0, pools.Errors);
    }

    [Fact]
    public void Collide_lets_particles_through_with_the_switch_off()
    {
        using var pools = new Pools(_shared);
        using var scene = new FloorScene(pools, Place.Y - 1f);
        pools.Collide = false;
        for (int tick = 0; tick < 90; tick++)
        {
            pools.Frame(DrawOf(Thrown(0.5f, ParticleHit.Bounce), Matrix4x4.CreateTranslation(Place), tick * Tick));
        }

        var live = States(pools.State()).Where(s => s.Alive).ToArray();
        Assert.Contains(live, s => s.Position.Y < scene.Floor - 1f);
        Assert.Equal(0, pools.Errors);
    }

    [Fact]
    public void Collide_sticks_particles_where_they_hit()
    {
        using var pools = new Pools(_shared);
        using var scene = new FloorScene(pools, Place.Y - 1f);
        for (int tick = 0; tick < 90; tick++)
        {
            pools.Frame(DrawOf(Thrown(0.5f, ParticleHit.Stick), Matrix4x4.CreateTranslation(Place), tick * Tick));
        }

        var first = States(pools.State()).Where(s => s.Alive).ToArray();
        for (int tick = 90; tick < 100; tick++)
        {
            pools.Frame(DrawOf(Thrown(0.5f, ParticleHit.Stick), Matrix4x4.CreateTranslation(Place), tick * Tick));
        }

        var later = States(pools.State()).Where(s => s.Alive).ToDictionary(s => s.Birth);

        // A second and a half on, every particle has come down: each lies on the floor and stays put.
        Assert.Equal(256, first.Length);
        foreach (var s in first)
        {
            Assert.True(MathF.Abs(s.Position.Y - scene.Floor) < 1e-3f, $"Birth {s.Birth} is at {s.Position.Y}, not on the floor.");
            Assert.True(Vector3.Distance(s.Position, later[s.Birth].Position) < 1e-5f, $"Birth {s.Birth} moved after it stuck.");
        }

        Assert.Equal(0, pools.Errors);
    }

    [Fact]
    public void Collide_kills_particles_where_they_hit()
    {
        using var pools = new Pools(_shared);
        using var scene = new FloorScene(pools, Place.Y - 1f);
        int most = 0;
        for (int tick = 0; tick < 90; tick++)
        {
            pools.Frame(DrawOf(Thrown(0.5f, ParticleHit.Die), Matrix4x4.CreateTranslation(Place), tick * Tick));
            most = Math.Max(most, States(pools.State()).Count(s => s.Alive));
        }

        // Every particle came down within a second and a half, of a three-second life.
        Assert.Equal(256, most);
        Assert.Equal(0, States(pools.State()).Count(s => s.Alive));
        Assert.Equal(0, pools.Errors);
    }

    // A level floor at this height, filling the screen of a camera looking straight down on it: one depth all over, and
    // normals pointing up. Hands both to the pools and lets them collide.
    private sealed class FloorScene : IDisposable
    {
        private readonly GpuDevice _device;
        private readonly TextureId _depth;
        private readonly TextureId _normal;

        public FloorScene(Pools pools, float floor)
        {
            Floor = floor;
            _device = pools.Device;
            var view = Matrix4x4.CreateLookAt(new Vector3(Place.X, 30f, Place.Z), new Vector3(Place.X, 0f, Place.Z), Vector3.UnitZ);
            var viewProjection = view * Matrix4x4.CreateOrthographic(40f, 40f, 1f, 100f);
            var onFloor = Vector4.Transform(new Vector4(Place.X, floor, Place.Z, 1f), viewProjection);
            float[] depths = [.. Enumerable.Repeat(onFloor.Z / onFloor.W, 16)];
            Half[] normals = [.. Enumerable.Range(0, 16).SelectMany(_ => new[] { Half.Zero, Half.One, Half.Zero, Half.Zero })];
            _depth = Upload(GpuFormat.R32Float, MemoryMarshal.AsBytes(depths.AsSpan()), out var depth);
            _normal = Upload(GpuFormat.Rgba16Float, MemoryMarshal.AsBytes(normals.AsSpan()), out var normal);
            pools.Particles.SetScene(depth, normal);
            pools.Camera = new TransparentView(Eye, Forward, viewProjection);
            pools.Collide = true;
        }

        public float Floor { get; }

        private TextureId Upload(GpuFormat format, ReadOnlySpan<byte> bytes, out ViewId view)
        {
            var texture = _device.CreateTexture(new TextureDescription(4, 4, format, TextureUsage.Sampled | TextureUsage.CopyDestination));
            _device.WriteTexture(texture, default, bytes);
            view = _device.CreateView(texture, default);
            return texture;
        }

        public void Dispose()
        {
            _device.Destroy(_depth);
            _device.Destroy(_normal);
        }
    }
}
