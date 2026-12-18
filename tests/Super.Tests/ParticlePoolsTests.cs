using System.Numerics;
using Rendition;

namespace Super.Tests;

public class ParticlePoolsTests
{
    private const float Tick = 0.1f;

    [Fact]
    public void A_new_pool_steps_from_its_start_up_to_its_age()
    {
        var pools = new ParticlePools();

        var work = Assert.Single(Frame(pools, At(Rate(), 0.25f)));

        Assert.True(work.Reset);
        var steps = work.Steps.ToArray();
        Assert.Equal(3, steps.Length);
        Assert.Equal([0f, 0.1f, 0.2f], steps.Select(s => MathF.Round(s.Time, 5)));
        Assert.All(steps, s => Assert.Equal(0.1f, s.Seconds, 5));
        Assert.Equal([(0L, 1L), (1L, 2L), (2L, 3L)], steps.Select(s => (s.FirstBirth, s.EndBirth)));
        Assert.Equal(0.5f, work.Blend, 1e-5f);
    }

    [Fact]
    public void A_new_pool_seen_late_starts_one_lifetime_back()
    {
        var pools = new ParticlePools();

        var work = Assert.Single(Frame(pools, At(Rate(), 10.05f)));

        Assert.Equal(9f, work.Steps.Span[0].Time, 1e-4f);
        Assert.Equal(11, work.Steps.Length);
    }

    [Fact]
    public void A_pool_drawn_again_carries_on_from_its_last_state()
    {
        var pools = new ParticlePools();
        var program = Rate();
        Frame(pools, At(program, 1.05f));

        var work = Assert.Single(Frame(pools, At(program, 1.15f)));

        Assert.False(work.Reset);
        var step = Assert.Single(work.Steps.ToArray());
        Assert.Equal(1.1f, step.Time, 1e-5f);
        Assert.Equal((11L, 12L), (step.FirstBirth, step.EndBirth));
        Assert.Equal(0.5f, work.Blend, 1e-4f);
    }

    [Fact]
    public void Drawn_twice_in_a_frame_steps_once()
    {
        var pools = new ParticlePools();
        var program = Rate();

        Assert.Single(Frame(pools, At(program, 0.25f), At(program, 0.25f)));
    }

    [Fact]
    public void A_smaller_age_restarts_the_pool()
    {
        var pools = new ParticlePools();
        var program = Rate();
        Frame(pools, At(program, 1f));

        var work = Assert.Single(Frame(pools, At(program, 0.5f)));

        Assert.True(work.Reset);
        Assert.Equal(0f, work.Steps.Span[0].Time);
    }

    [Fact]
    public void A_long_jump_runs_at_most_the_step_cap()
    {
        var pools = new ParticlePools();
        var program = Rate(lifetime: 50f);
        Frame(pools, At(program, 0.05f));

        var work = Assert.Single(Frame(pools, At(program, 99.95f)));

        var steps = work.Steps.ToArray();
        Assert.Equal(ParticlePools.MaxStepsPerFrame, steps.Length);
        Assert.Equal(0.1f, steps[0].Time, 1e-5f);
        Assert.Equal(100f, steps[^1].Time + steps[^1].Seconds, 1e-3f);
        Assert.Equal(1L, steps[0].FirstBirth);
        Assert.Equal(1000L, steps[^1].EndBirth);
        for (int i = 1; i < steps.Length; i++)
        {
            Assert.Equal(steps[i - 1].EndBirth, steps[i].FirstBirth);
        }
    }

    [Fact]
    public void A_pool_not_drawn_is_freed_at_the_end_of_the_frame()
    {
        var pools = new ParticlePools();
        var freed = new List<PoolRange>();
        pools.Freed += freed.Add;
        Frame(pools, At(Rate(count: 40), 0.25f));

        Assert.Empty(Frame(pools));

        Assert.Equal([new PoolRange(0, 40)], freed);
    }

    [Fact]
    public void A_burst_pool_past_its_duration_is_freed()
    {
        var pools = new ParticlePools();
        var freed = new List<PoolRange>();
        pools.Freed += freed.Add;
        var burst = ParticleCompiler.ProgramOf(new ParticleEmitter(30, 1f).Simulated());
        Assert.Single(Frame(pools, At(burst, 0.5f)));

        Assert.Empty(Frame(pools, At(burst, 5f)));

        Assert.Equal([new PoolRange(0, 30)], freed);
    }

    [Fact]
    public void A_pool_that_doesnt_fit_waits()
    {
        var pools = new ParticlePools(100);
        var first = At(Rate(count: 60), 0.25f, key: 1);
        var second = At(Rate(count: 60), 0.25f, key: 2);

        var work = Assert.Single(Frame(pools, first, second));
        Assert.Equal(new PoolRange(0, 60), work.Range);

        var waited = Assert.Single(Frame(pools, second));
        Assert.True(waited.Reset);
        Assert.Equal(new PoolRange(0, 60), waited.Range);
    }

    [Fact]
    public void Freed_ranges_merge()
    {
        var pools = new ParticlePools(30);
        var a = At(Rate(count: 10), 0.25f, key: 1);
        var b = At(Rate(count: 10), 0.25f, key: 2);
        var c = At(Rate(count: 10), 0.25f, key: 3);
        Assert.Equal(3, Frame(pools, a, b, c).Length);
        Frame(pools, a, c);

        var work = Frame(pools, c, At(Rate(count: 20), 0.25f, key: 4));

        Assert.Equal(new PoolRange(0, 20), Assert.Single(work, w => w.Range.Count == 20).Range);
    }

    private static ParticleProgram Rate(float lifetime = 1f, int count = 100) =>
        ParticleCompiler.ProgramOf(new ParticleEmitter(count, lifetime, lifetimeSpread: 0f).Simulated().Rate(10f));

    private static SimulatedParticleDraw At(ParticleProgram program, float age, long key = 1) =>
        new(key, program, Matrix4x4.Identity, age, Tick, 0);

    private static PoolWork[] Frame(ParticlePools pools, params SimulatedParticleDraw[] draws)
    {
        pools.BeginFrame();
        foreach (var draw in draws)
        {
            pools.Draw(draw);
        }

        pools.EndFrame();
        return pools.Work.ToArray();
    }
}
