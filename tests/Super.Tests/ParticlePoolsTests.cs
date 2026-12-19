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
    public void Each_draw_of_a_shared_key_gets_its_own_pool()
    {
        var pools = new ParticlePools();
        var program = Rate(count: 40);

        var work = Frame(pools, At(program, 0.25f), At(program, 0.25f), At(program, 0.25f));

        Assert.Equal([new PoolRange(0, 40), new PoolRange(40, 40), new PoolRange(80, 40)], work.Select(w => w.Range));
    }

    [Fact]
    public void Pools_of_a_shared_key_carry_on_in_draw_order()
    {
        var pools = new ParticlePools();
        var smoke = Rate(count: 40);
        var sparks = Rate(lifetime: 2f, count: 20);
        Frame(pools, At(smoke, 1.05f), At(sparks, 1.05f));

        var work = Frame(pools, At(smoke, 1.15f), At(sparks, 1.15f));

        Assert.Equal([false, false], work.Select(w => w.Reset));
        Assert.Equal([new PoolRange(0, 40), new PoolRange(40, 20)], work.Select(w => w.Range));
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

        var work = Assert.Single(Frame(pools, At(program, 39.95f)));

        Assert.False(work.Reset);
        var steps = work.Steps.ToArray();
        Assert.Equal(ParticlePools.MaxStepsPerFrame, steps.Length);
        Assert.Equal(0.1f, steps[0].Time, 1e-5f);
        Assert.Equal(40f, steps[^1].Time + steps[^1].Seconds, 1e-3f);
        Assert.Equal(1L, steps[0].FirstBirth);
        Assert.Equal(400L, steps[^1].EndBirth);
        for (int i = 1; i < steps.Length; i++)
        {
            Assert.Equal(steps[i - 1].EndBirth, steps[i].FirstBirth);
        }
    }

    [Fact]
    public void A_jump_past_a_lifetime_starts_again_warmed_up()
    {
        var pools = new ParticlePools();
        var program = Rate(lifetime: 1f);
        Frame(pools, At(program, 0.05f));

        var work = Assert.Single(Frame(pools, At(program, 1000.05f)));

        Assert.True(work.Reset);
        var steps = work.Steps.ToArray();
        Assert.Equal(11, steps.Length);
        Assert.Equal(999f, steps[0].Time, 1e-2f);
        Assert.All(steps, s => Assert.Equal(0.1f, s.Seconds, 1e-3f));
        // One birth a tick, give or take the rounding of ticks that land on birth times, never a lifetime's worth.
        Assert.All(steps, s => Assert.InRange(s.EndBirth - s.FirstBirth, 0L, 2L));
        Assert.InRange(steps[^1].EndBirth - steps[0].FirstBirth, 10L, 12L);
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

    [Fact]
    public void A_hit_emitter_steps_in_its_own_pool_after_its_parent_with_no_births_of_its_own()
    {
        var pools = new ParticlePools();
        var splash = new ParticleEmitter(30, 0.5f).Simulated();
        var program = ParticleCompiler.ProgramOf(Raining().Bounce().OnHit(splash, perHit: 3));

        var work = Frame(pools, At(program, 2.05f));

        Assert.Equal(2, work.Length);
        var (parent, child) = (work[0], work[1]);
        Assert.Equal(new PoolRange(100, 30), child.Range);
        Assert.Equal(new PoolFamily(0, 0, 1, -1), parent.Family);
        Assert.Equal(new PoolFamily(1, 3, -1, -1), child.Family);
        Assert.Equal(parent.Steps.ToArray().Select(s => (s.Time, s.Seconds)), child.Steps.ToArray().Select(s => (s.Time, s.Seconds)));
        Assert.All(child.Steps.ToArray(), s => Assert.Equal(s.FirstBirth, s.EndBirth));
        Assert.Equal((parent.Reset, parent.Blend), (child.Reset, child.Blend));
    }

    [Fact]
    public void A_death_emitter_of_a_death_emitter_is_a_generation_further_on()
    {
        var pools = new ParticlePools();
        var smoke = new ParticleEmitter(10, 1f).Simulated();
        var embers = new ParticleEmitter(20, 1f).Simulated().OnDeath(smoke, perDeath: 2);
        var program = ParticleCompiler.ProgramOf(Raining().OnDeath(embers));

        var work = Frame(pools, At(program, 0.25f));

        Assert.Equal(
            [new PoolFamily(0, 0, -1, 1), new PoolFamily(1, 1, -1, 2), new PoolFamily(2, 2, -1, -1)],
            work.Select(w => w.Family));
    }

    [Fact]
    public void A_started_pool_starts_again_with_its_parent_and_carries_on_with_it()
    {
        var pools = new ParticlePools();
        var program = ParticleCompiler.ProgramOf(Raining().OnDeath(new ParticleEmitter(10, 1f).Simulated()));
        Frame(pools, At(program, 1.05f));

        var carried = Frame(pools, At(program, 1.15f));
        var restarted = Frame(pools, At(program, 0.55f));

        Assert.Equal([false, false], carried.Select(w => w.Reset));
        Assert.Equal([true, true], restarted.Select(w => w.Reset));
    }

    [Fact]
    public void A_parent_whose_started_pool_doesnt_fit_starts_nothing()
    {
        var pools = new ParticlePools(150);
        var program = ParticleCompiler.ProgramOf(Raining().OnDeath(new ParticleEmitter(60, 1f).Simulated()));

        var work = Assert.Single(Frame(pools, At(program, 0.25f)));

        Assert.Equal(new PoolFamily(0, 0, -1, -1), work.Family);
    }

    [Fact]
    public void A_started_pool_whose_parent_doesnt_fit_gets_no_work()
    {
        var pools = new ParticlePools(150);
        var program = ParticleCompiler.ProgramOf(Raining().OnDeath(new ParticleEmitter(10, 1f).Simulated()));
        Frame(pools, At(Rate(count: 100), 0.25f, key: 9));

        var work = Frame(pools, At(Rate(count: 100), 0.35f, key: 9), At(program, 0.25f));

        Assert.Equal([new PoolRange(0, 100)], work.Select(w => w.Range));
    }

    private static ParticleEmitter Raining() => new ParticleEmitter(100, 1f, lifetimeSpread: 0f).Simulated().Rate(10f);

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
