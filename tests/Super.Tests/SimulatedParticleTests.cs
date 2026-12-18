namespace Super.Tests;

public class SimulatedParticleTests
{
    [Fact]
    public void Simulated_marks_the_emitter_and_keeps_its_nodes()
    {
        var plain = new ParticleEmitter(100, 1f).Gravity(9.8f);

        var simulated = plain.Simulated();

        Assert.False(plain.IsSimulated);
        Assert.True(simulated.IsSimulated);
        Assert.Equal(plain.Duration, simulated.Duration);
        Assert.Contains("Gravity", simulated.ToString());
    }

    [Fact]
    public void Rate_never_ends() =>
        Assert.Equal(float.PositiveInfinity, new ParticleEmitter(1000, 2f).Simulated().Rate(500f).Duration);

    [Fact]
    public void Rate_on_an_emitter_that_isnt_simulated_says_to_simulate_it()
    {
        var error = Assert.Throws<InvalidOperationException>(() => new ParticleEmitter(1000, 2f).Rate(500f));

        Assert.Equal("Rate needs a simulated emitter: call .Simulated() before .Rate(…).", error.Message);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(-1f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void Rate_needs_a_positive_rate(float perSecond)
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => new ParticleEmitter(1000, 2f).Simulated().Rate(perSecond));

        Assert.Equal("perSecond", error.ParamName);
    }

    [Fact]
    public void An_emitter_takes_up_to_262144_particles()
    {
        Assert.Equal(262_144, new ParticleEmitter(262_144, 1f).Simulated().Count);

        var error = Assert.Throws<ArgumentOutOfRangeException>(() => new ParticleEmitter(262_145, 1f));
        Assert.Contains("An emitter needs 1 to 262144 particles.", error.Message);
    }

    [Fact]
    public void ToString_lists_simulated_and_rate()
    {
        string text = new ParticleEmitter(1000, 2f).Simulated().Rate(500f).ToString();

        Assert.Contains("Simulated", text);
        Assert.Contains("Rate { PerSecond = 500 }", text);
    }

    [Fact]
    public void Simulated_twice_is_the_same_as_once()
    {
        var once = new ParticleEmitter(10, 1f).Simulated();

        Assert.True(once.Simulated().IsSimulated);
        Assert.Equal(once.ToString(), once.Simulated().ToString());
    }

    [Fact]
    public void A_burst_of_an_effect_that_never_ends_says_to_use_an_emitter()
    {
        var endless = new ParticleEmitter(1000, 2f).Simulated().Rate(100f);

        var error = Assert.Throws<ArgumentException>(() => new Burst(endless));

        Assert.Equal("Effect", error.ParamName);
        Assert.StartsWith("A burst plays its effect once, and this one never ends: use an Emitter for it.", error.Message);
    }

    [Fact]
    public void A_simulated_emitter_moved_by_another_setting_stays_simulated() =>
        Assert.True(new ParticleEmitter(10, 1f).Simulated().FromSphere(1f).WithCount(20).Seed(3).IsSimulated);
}
