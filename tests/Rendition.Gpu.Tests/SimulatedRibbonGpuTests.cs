using System.Numerics;
using Super;

namespace Rendition.Gpu.Tests;

// Simulated particles drawn as a ribbon: each one a segment back to the particle born just before it.
public sealed partial class SimulatedParticlesGpuTests
{
    // Born at a point thirty times a second and rising at two metres a second, so the oldest is the highest and each
    // birth is a fifteenth of a metre under the one before it. They thin from 0.4 m wide to 0.1 m over their life.
    private static ParticleEmitter Rising(bool ribbon)
    {
        var emitter = new ParticleEmitter(64, 1f, 0f).Simulated().Rate(30f).FromPoint().Velocity(new Vector3(0f, 2f, 0f))
            .Size(0.4f, 0.1f, Easing.Linear, 0f);
        return ribbon ? emitter.Ribbon() : emitter;
    }

    [Fact]
    public void A_ribbon_links_each_particle_to_the_one_born_before_it()
    {
        using var pools = new Pools(_shared);
        for (int tick = 0; tick < 20; tick++)
        {
            pools.Frame(DrawOf(Rising(ribbon: true), Matrix4x4.CreateTranslation(Place), tick * Tick));
        }

        var drawn = pools.Drawn().OrderByDescending(p => p.Position.Y).ToArray();

        Assert.True(drawn.Length >= 8, $"Only {drawn.Length} particles are drawn.");
        Assert.All(drawn, p => Assert.True((p.SpriteFlags & Particle.Ribbon) != 0, "A particle isn't drawn as a ribbon."));
        Assert.Equal(Vector3.Zero, drawn[0].Stretch);
        for (int i = 1; i < drawn.Length; i++)
        {
            var reach = drawn[i].Position + drawn[i].Stretch;
            Assert.True(Vector3.Distance(drawn[i - 1].Position, reach) < 1e-4f,
                $"Particle {i} at {drawn[i].Position} reaches to {reach}, not to the one born before it at {drawn[i - 1].Position}.");
            Assert.True(MathF.Abs(drawn[i].Facing.X - drawn[i - 1].Size) < 1e-5f,
                $"Particle {i} ends {drawn[i].Facing.X} wide, where the one born before it is {drawn[i - 1].Size}.");
            Assert.True(drawn[i - 1].Size < drawn[i].Size, "The older particle isn't the thinner one.");
        }

        Assert.Equal(0, pools.Errors);
    }

    [Fact]
    public void Particles_without_a_ribbon_reach_nowhere()
    {
        using var pools = new Pools(_shared);
        for (int tick = 0; tick < 20; tick++)
        {
            pools.Frame(DrawOf(Rising(ribbon: false), Matrix4x4.CreateTranslation(Place), tick * Tick));
        }

        var drawn = pools.Drawn();

        Assert.True(drawn.Length >= 8, $"Only {drawn.Length} particles are drawn.");
        Assert.All(drawn, p => Assert.Equal(0, p.SpriteFlags & Particle.Ribbon));
        Assert.All(drawn, p => Assert.Equal(Vector3.Zero, p.Stretch));
        Assert.Equal(0, pools.Errors);
    }
}
