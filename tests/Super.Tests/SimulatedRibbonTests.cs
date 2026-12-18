using Rendition;

namespace Super.Tests;

public class SimulatedRibbonTests
{
    private static ParticleEmitter Trail() => new ParticleEmitter(100, 1f).Simulated().Rate(30f);

    [Fact]
    public void A_ribbon_compiles_to_the_ribbon_flag()
    {
        var program = ParticleCompiler.Compile(Trail().Ribbon());

        Assert.Equal(Particle.Ribbon, program.Settings.Sprite.Flags);
    }

    [Fact]
    public void A_ribbon_keeps_its_sprite_flags()
    {
        var sprite = new ParticleSprite(new TextureRef(3)) { Additive = true };

        var program = ParticleCompiler.Compile(Trail().Sprite(sprite).Ribbon());

        Assert.Equal(Particle.Ribbon | Particle.Additive, program.Settings.Sprite.Flags);
        Assert.Equal(4, program.Settings.Sprite.Texture);
    }

    [Fact]
    public void Particles_without_a_ribbon_have_no_ribbon_flag() =>
        Assert.Equal(0, ParticleCompiler.Compile(Trail()).Settings.Sprite.Flags);

    [Fact]
    public void Ribbon_on_an_emitter_that_isnt_simulated_says_to_simulate_it()
    {
        var error = Assert.Throws<InvalidOperationException>(() => new ParticleEmitter(100, 1f).Ribbon());

        Assert.Equal("Ribbon needs a simulated emitter: call .Simulated() before .Ribbon(…).", error.Message);
    }

    [Fact]
    public void An_event_emitter_cant_be_a_ribbon()
    {
        var error = Assert.Throws<ArgumentException>(() => Trail().OnDeath(Trail().Ribbon()));

        Assert.Equal("emitter", error.ParamName);
        Assert.StartsWith(
            "OnDeath's emitter can't be a ribbon: its particles start at different places, so a ribbon would join them up.", error.Message);
    }
}
