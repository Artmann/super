using System.Numerics;
using Rendition;

namespace Super.Tests;

public class SimulatedCollisionTests
{
    private static ParticleEmitter Sparks() => new ParticleEmitter(100, 1f).Simulated();

    [Fact]
    public void A_floor_on_a_simulated_emitter_compiles_to_a_floor_op_each_tick()
    {
        var program = ParticleCompiler.Compile(Sparks().Gravity(9.8f).Bounce(floor: -0.5f, bounce: 0.6f, friction: 0.1f));

        var floor = program.Update[1];
        Assert.Equal(ParticleOpCode.CollideFloor, floor.Code);
        Assert.Equal(new Vector4(-0.5f, 0.6f, 0.1f, 0f), floor.A);
    }

    [Fact]
    public void Only_the_last_floor_counts()
    {
        var program = ParticleCompiler.Compile(Sparks().Bounce(floor: 1f).Bounce(floor: 2f));

        var floor = Assert.Single(program.Update);
        Assert.Equal(2f, floor.A.X);
    }

    [Fact]
    public void Collide_compiles_to_a_depth_op_each_tick_with_what_a_hit_does()
    {
        var program = ParticleCompiler.Compile(Sparks().Collide(bounce: 0.4f, friction: 0.3f, onHit: ParticleHit.Die));

        var collide = Assert.Single(program.Update);
        Assert.Equal(ParticleOpCode.CollideDepth, collide.Code);
        Assert.Equal(new Vector4(0.4f, 0.3f, (float)ParticleHit.Die, 0f), collide.A);
    }

    [Fact]
    public void Collide_on_an_emitter_that_isnt_simulated_says_to_simulate_it()
    {
        var error = Assert.Throws<InvalidOperationException>(() => new ParticleEmitter(100, 1f).Collide());

        Assert.Equal("Collide needs a simulated emitter: call .Simulated() before .Collide(…).", error.Message);
    }

    [Theory]
    [InlineData(-0.1f, 0f)]
    [InlineData(1.1f, 0f)]
    [InlineData(0f, -0.1f)]
    [InlineData(0f, 1.1f)]
    [InlineData(float.NaN, 0f)]
    public void Collide_needs_a_bounce_and_friction_from_0_to_1(float bounce, float friction)
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => Sparks().Collide(bounce, friction));

        Assert.Contains("must be from 0 to 1.", error.Message);
    }

    [Fact]
    public void OnDeath_hands_each_death_to_another_simulated_emitter()
    {
        var smoke = new ParticleEmitter(400, 2f).Simulated();

        var program = ParticleCompiler.Compile(Sparks().OnDeath(smoke, perDeath: 4));

        var child = Assert.Single(program.Children);
        Assert.Same(ParticleCompiler.ProgramOf(smoke), child.Program);
        Assert.Equal(4, child.PerEvent);
        Assert.Equal(ParticleEvent.Death, child.On);
        Assert.Empty(program.Update);
    }

    [Fact]
    public void An_emitter_lasts_until_the_particles_its_events_start_have_gone_too()
    {
        // The sparks all go by 0.5 s; one dying then leaves smoke for up to 3 s, whose own deaths leave ash for up to 0.75 s.
        var ash = new ParticleEmitter(10, 0.5f, lifetimeSpread: 0.5f).Simulated();
        var smoke = new ParticleEmitter(400, 2f, lifetimeSpread: 0.5f).Simulated().OnDeath(ash);
        var sparks = new ParticleEmitter(30, 0.5f, lifetimeSpread: 0f).Simulated().Burst();

        var lasting = sparks.OnDeath(smoke);

        Assert.Equal(0.5f, sparks.Duration, 1e-5f);
        Assert.Equal(4.25f, lasting.Duration, 1e-5f);
        Assert.Equal(4.25f, ParticleCompiler.Compile(lasting).Duration, 1e-5f);
    }

    [Fact]
    public void OnHit_after_a_floor_or_a_collide_hands_on_each_hit()
    {
        var splash = new ParticleEmitter(400, 0.5f).Simulated();

        var floored = ParticleCompiler.Compile(Sparks().Bounce().OnHit(splash, perHit: 3));
        var collided = ParticleCompiler.Compile(Sparks().Collide().OnHit(splash));

        Assert.Equal((ParticleEvent.Hit, 3), (floored.Children[0].On, floored.Children[0].PerEvent));
        Assert.Equal((ParticleEvent.Hit, 1), (collided.Children[0].On, collided.Children[0].PerEvent));
    }

    [Fact]
    public void OnHit_with_nothing_to_hit_says_what_to_add()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Sparks().OnHit(new ParticleEmitter(10, 1f).Simulated()));

        Assert.Equal("OnHit needs something to hit: call .Collide(…) or .Bounce(…) before .OnHit(…).", error.Message);
    }

    [Fact]
    public void An_event_emitter_must_be_simulated_too()
    {
        var error = Assert.Throws<ArgumentException>(() => Sparks().OnDeath(new ParticleEmitter(10, 1f)));

        Assert.Equal("emitter", error.ParamName);
        Assert.StartsWith("OnDeath's emitter must be simulated too: call .Simulated() on it.", error.Message);
    }

    [Fact]
    public void OnDeath_on_an_emitter_that_isnt_simulated_says_to_simulate_it()
    {
        var error = Assert.Throws<InvalidOperationException>(() => new ParticleEmitter(10, 1f).OnDeath(Sparks()));

        Assert.Equal("OnDeath needs a simulated emitter: call .Simulated() before .OnDeath(…).", error.Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1025)]
    public void Each_event_starts_1_to_1024_particles(int perDeath)
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => Sparks().OnDeath(Sparks(), perDeath));

        Assert.Equal("perDeath", error.ParamName);
    }

    [Fact]
    public void Only_the_last_of_each_event_counts()
    {
        var first = new ParticleEmitter(10, 1f).Simulated();
        var last = new ParticleEmitter(20, 1f).Simulated();
        var hit = new ParticleEmitter(30, 1f).Simulated();

        var program = ParticleCompiler.Compile(Sparks().Bounce().OnDeath(first).OnHit(hit).OnDeath(last));

        Assert.Equal(
            [(ParticleEvent.Hit, 30), (ParticleEvent.Death, 20)],
            program.Children.Select(child => (child.On, child.Program.Settings.Count)).OrderBy(pair => pair.On));
    }

    [Fact]
    public void ToString_lists_the_collisions_and_events()
    {
        string text = Sparks().Collide(onHit: ParticleHit.Stick).OnDeath(new ParticleEmitter(10, 1f).Simulated(), 2).ToString();

        Assert.Contains("Collide { Bounce = 0.3, Friction = 0.2, OnHit = Stick }", text);
        Assert.Contains("OnDeath { PerEvent = 2 }", text);
    }
}
