using System.Numerics;
using Rendition;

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

    [Fact]
    public void Each_node_compiles_to_its_op_in_its_stage()
    {
        var emitter = new ParticleEmitter(100, 1f).Simulated()
            .FromSphere(2f).Outward(3f).Gravity(9.8f).Drag(0.5f).Size(0.2f, 0.1f).Fade(0.2f, 0.3f);

        var program = ParticleCompiler.Compile(emitter);

        Assert.Equal([ParticleOpCode.ShapeSphere, ParticleOpCode.SpeedOutward], program.Spawn.Select(op => op.Code));
        Assert.Equal([ParticleOpCode.ForceGravity, ParticleOpCode.ForceDrag], program.Update.Select(op => op.Code));
        Assert.Equal([ParticleOpCode.LookSize, ParticleOpCode.LookFade], program.Write.Select(op => op.Code));
        Assert.Equal(2f, program.Spawn[0].A.X);
    }

    [Fact]
    public void Each_op_keeps_the_salt_its_node_rolls_with()
    {
        // The shape rolls with salt 64, and the nth node added with (n + 2) * 64.
        var emitter = new ParticleEmitter(100, 1f).Simulated().FromSphere(2f).Outward(3f).Gravity(9.8f, 0.2f);

        var program = ParticleCompiler.Compile(emitter);

        Assert.Equal([64u, 128u], program.Spawn.Select(op => op.Salt));
        Assert.Equal(192u, program.Update[0].Salt);
    }

    [Fact]
    public void Gradient_stops_go_into_the_tables()
    {
        var red = new Vector3(1f, 0f, 0f);
        var green = new Vector3(0f, 1f, 0f);
        var blue = new Vector3(0f, 0f, 1f);
        var emitter = new ParticleEmitter(100, 1f).Simulated().Opacity(0.5f).Gradient((0f, red), (0.4f, green), (1f, blue));

        var program = ParticleCompiler.Compile(emitter);

        var gradient = program.Write[1];
        Assert.Equal(ParticleOpCode.LookGradient, gradient.Code);
        Assert.Equal(3u, gradient.TableCount);
        Assert.Equal(
            [new Vector4(red, 0f), new Vector4(green, 0.4f), new Vector4(blue, 1f)],
            program.Tables.Skip((int)gradient.Table).Take(3));
    }

    [Fact]
    public void Wind_carries_the_drag_that_pulls_particles_along_with_it()
    {
        var emitter = new ParticleEmitter(100, 1f).Simulated().Wind(new Vector3(2f, 0f, 0f)).Drag(0.5f).Drag(1f);

        var wind = ParticleCompiler.Compile(emitter).Update[0];

        Assert.Equal(ParticleOpCode.ForceWind, wind.Code);
        Assert.Equal(new Vector4(2f, 0f, 0f, 1.5f), wind.A);
    }

    [Fact]
    public void Births_before_a_time_match_each_birth_node()
    {
        Assert.Equal(0, Births(new ParticleEmitter(100, 1f).Simulated(), 0f));
        Assert.Equal(100, Births(new ParticleEmitter(100, 1f).Simulated(), 0.01f));
        Assert.Equal(100, Births(new ParticleEmitter(100, 1f).Simulated(), 50f));
        Assert.Equal(50, Births(new ParticleEmitter(100, 1f).Simulated().Over(2f), 1f));
        Assert.Equal(100, Births(new ParticleEmitter(100, 1f).Simulated().Over(2f), 9f));
        Assert.Equal(60, Births(new ParticleEmitter(90, 1f).Simulated().Pulses(3, 0.5f), 0.75f));
        Assert.Equal(25, Births(new ParticleEmitter(100, 1f).Simulated().Rate(10f), 2.5f));
        Assert.Equal(3, Births(new ParticleEmitter(100, 1f).Simulated().Rate(10f), 0.3f));
    }

    private static long Births(ParticleEmitter emitter, float time)
    {
        var settings = ParticleCompiler.Compile(emitter).Settings;
        return settings.Birth.BirthsBefore(time, settings.Count);
    }

    [Fact]
    public void A_stateless_emitter_has_no_program()
    {
        var error = Assert.Throws<InvalidOperationException>(() => ParticleCompiler.Compile(new ParticleEmitter(100, 1f)));

        Assert.Equal("Only a simulated emitter runs on the GPU: call .Simulated() on it first.", error.Message);
    }

    [Fact]
    public void A_floor_on_a_simulated_emitter_says_it_comes_later()
    {
        var error = Assert.Throws<NotSupportedException>(() => ParticleCompiler.Compile(new ParticleEmitter(100, 1f).Simulated().Bounce()));

        Assert.Equal("Floor on a simulated emitter comes in a later version.", error.Message);
    }

    [Fact]
    public void A_count_range_on_a_simulated_emitter_says_it_comes_later()
    {
        var error = Assert.Throws<NotSupportedException>(() => ParticleCompiler.Compile(new ParticleEmitter(100, 1f).Simulated().WithCount(10, 20)));

        Assert.Equal("A count range on a simulated emitter comes in a later version.", error.Message);
    }

    [Fact]
    public void The_program_is_compiled_once()
    {
        var emitter = new ParticleEmitter(100, 1f).Simulated().Gravity(9.8f);

        Assert.Same(ParticleCompiler.ProgramOf(emitter), ParticleCompiler.ProgramOf(emitter));
    }

    [Fact]
    public void A_simulated_layer_is_handed_on_not_evaluated()
    {
        var stateless = new ParticleEmitter(20, 2f);
        var simulated = new ParticleEmitter(30, 2f).Simulated();
        var effect = new ParticleEffect().Add(stateless).Add(simulated);
        var view = new View();
        view.Begin(0f, 0, 1f / 30f);

        view.Effects.Particles(7, effect, Vector3.Zero, 0.5f);

        Assert.Equal(20, view.Effects.DrawnParticles.Length);
        var draw = Assert.Single(view.Effects.ParticleDraws.Simulated);
        Assert.Equal(0.5f, draw.Age);
        Assert.Same(ParticleCompiler.ProgramOf(simulated), draw.Program);
        Assert.Equal(1f / 30f, draw.TickSeconds);
    }

    [Fact]
    public void A_layers_offset_moves_its_transform()
    {
        var effect = new ParticleEffect().Add(new ParticleEmitter(10, 2f).Simulated(), offset: new Vector3(1f, 2f, 3f));
        var view = new View();

        view.Effects.Particles(7, effect, new Vector3(10f, 0f, 0f), 0.5f);

        Assert.Equal(new Vector3(11f, 2f, 3f), view.Effects.ParticleDraws.Simulated[0].Transform.Translation);
    }

    [Fact]
    public void A_layers_delay_comes_off_its_age()
    {
        var effect = new ParticleEffect().Add(new ParticleEmitter(10, 2f).Simulated(), delay: 0.2f);
        var view = new View();

        view.Effects.Particles(7, effect, Vector3.Zero, 0.5f);
        Assert.Equal(0.3f, view.Effects.ParticleDraws.Simulated[0].Age, 5);

        view.Begin(0f);
        view.Effects.Particles(7, effect, Vector3.Zero, 0.1f);
        Assert.Empty(view.Effects.ParticleDraws.Simulated);
    }

    [Fact]
    public void Two_layers_of_one_draw_get_different_keys()
    {
        var emitter = new ParticleEmitter(10, 2f).Simulated();
        var effect = new ParticleEffect().Add(emitter).Add(emitter);
        var view = new View();

        view.Effects.Particles(7, effect, Vector3.Zero, 0.5f);

        Assert.Equal(2, view.Effects.ParticleDraws.Simulated.Count);
        Assert.NotEqual(view.Effects.ParticleDraws.Simulated[0].Key, view.Effects.ParticleDraws.Simulated[1].Key);
    }

    [Fact]
    public void Past_its_duration_a_simulated_layer_is_not_handed_on()
    {
        var burst = new ParticleEmitter(10, 1f).Simulated();
        var rate = new ParticleEmitter(10, 1f).Simulated().Rate(10f);
        var view = new View();

        view.Effects.Particles(7, burst, Vector3.Zero, 5f);
        Assert.Empty(view.Effects.ParticleDraws.Simulated);

        view.Effects.Particles(7, rate, Vector3.Zero, 5f);
        Assert.Single(view.Effects.ParticleDraws.Simulated);
    }
}
