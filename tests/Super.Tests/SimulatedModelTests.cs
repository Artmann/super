using System.Numerics;
using Rendition;

namespace Super.Tests;

public class SimulatedModelTests
{
    private static ParticleEmitter Debris() => new ParticleEmitter(50, 2f).Simulated().Burst();

    [Fact]
    public void Model_on_an_emitter_that_isnt_simulated_says_to_simulate_it()
    {
        var error = Assert.Throws<InvalidOperationException>(() => new ParticleEmitter(50, 2f).Model(ModelRef.Cube));

        Assert.Equal("Model needs a simulated emitter: call .Simulated() before .Model(…).", error.Message);
    }

    [Fact]
    public void A_model_compiles_to_the_model_flag()
    {
        var program = ParticleCompiler.Compile(Debris().Model(ModelRef.Cube));

        Assert.Equal(Particle.Model, program.Settings.Sprite.Flags);
    }

    [Fact]
    public void A_ribbon_cant_be_drawn_as_models()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Debris().Ribbon().Model(ModelRef.Cube));

        Assert.Equal("An emitter is drawn as a ribbon or as models, not both.", error.Message);
    }

    [Fact]
    public void Models_cant_be_drawn_as_a_ribbon()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Debris().Model(ModelRef.Cube).Ribbon());

        Assert.Equal("An emitter is drawn as a ribbon or as models, not both.", error.Message);
    }

    [Fact]
    public void An_event_emitter_cant_be_drawn_as_models()
    {
        var error = Assert.Throws<ArgumentException>(() => Debris().OnDeath(Debris().Model(ModelRef.Cube)));

        Assert.Equal("emitter", error.ParamName);
        Assert.StartsWith("OnDeath's emitter can't be drawn as models: only an emitter of its own draws models.", error.Message);
    }

    [Fact]
    public void A_model_layer_hands_on_its_model_and_color_with_its_draw()
    {
        var sprites = Debris();
        var rocks = Debris().Model(ModelRef.Sphere, new Vector3(0.5f, 0.4f, 0.3f));
        var effect = new ParticleEffect().Add(sprites).Add(rocks);
        var view = new View();

        view.Effects.Particles(7, effect, Vector3.Zero, 0.5f);

        Assert.Equal(2, view.Effects.ParticleDraws.Simulated.Count);
        var model = Assert.Single(view.Effects.ParticleDraws.Models);
        Assert.Equal(1, model.Draw);
        Assert.Equal(ModelRef.Sphere, model.Model);
        Assert.Equal(new Vector3(0.5f, 0.4f, 0.3f), model.Color);
    }

    [Fact]
    public void A_new_frame_lets_go_of_the_models()
    {
        var effect = new ParticleEffect().Add(Debris().Model(ModelRef.Cube));
        var view = new View();
        view.Effects.Particles(7, effect, Vector3.Zero, 0.5f);

        view.Begin(0f);

        Assert.Empty(view.Effects.ParticleDraws.Models);
    }
}
