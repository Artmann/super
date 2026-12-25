using System.Globalization;
using System.Numerics;
using Rendition;

namespace Super.Tests;

public class SimulatedForcesTests
{
    private static ParticleEmitter Dust() => new ParticleEmitter(100, 1f).Simulated();

    [Fact]
    public void CurlNoise_compiles_to_an_update_op_with_its_strength_and_eddy_size()
    {
        var curl = Assert.Single(ParticleCompiler.Compile(Dust().CurlNoise(strength: 3f, size: 2f)).Update);

        Assert.Equal(ParticleOpCode.ForceCurl, curl.Code);
        Assert.Equal(new Vector4(3f, 0.5f, 0f, 0f), curl.A);
    }

    [Fact]
    public void Attract_compiles_to_an_update_op_with_its_point_and_strength()
    {
        var attract = Assert.Single(ParticleCompiler.Compile(Dust().Attract(new Vector3(1f, 2f, 3f), strength: 4f)).Update);

        Assert.Equal(ParticleOpCode.ForceAttract, attract.Code);
        Assert.Equal(new Vector4(1f, 2f, 3f, 4f), attract.A);
    }

    [Fact]
    public void Vortex_compiles_to_an_update_op_turning_this_many_radians_a_second_round_its_axis()
    {
        var vortex = Assert.Single(ParticleCompiler.Compile(Dust().Vortex(turnsPerSecond: 0.5f, axis: new Vector3(0f, 0f, 2f))).Update);

        Assert.Equal(ParticleOpCode.ForceVortex, vortex.Code);
        Assert.Equal(MathF.PI, vortex.A.X, 5);
        Assert.Equal(new Vector4(0f, 0f, 1f, 0f), vortex.B);
    }

    [Fact]
    public void Vortex_turns_round_up_unless_told_otherwise() =>
        Assert.Equal(new Vector4(0f, 1f, 0f, 0f), ParticleCompiler.Compile(Dust().Vortex(1f)).Update[0].B);

    [Fact]
    public void Each_force_needs_a_simulated_emitter()
    {
        var plain = new ParticleEmitter(100, 1f);

        Assert.Equal(
            "CurlNoise needs a simulated emitter: call .Simulated() before .CurlNoise(…).",
            Assert.Throws<InvalidOperationException>(() => plain.CurlNoise(1f)).Message);
        Assert.Equal(
            "Attract needs a simulated emitter: call .Simulated() before .Attract(…).",
            Assert.Throws<InvalidOperationException>(() => plain.Attract(Vector3.Zero, 1f)).Message);
        Assert.Equal(
            "Vortex needs a simulated emitter: call .Simulated() before .Vortex(…).",
            Assert.Throws<InvalidOperationException>(() => plain.Vortex(1f)).Message);
    }

    [Fact]
    public void A_vortex_needs_an_axis_with_a_length()
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => Dust().Vortex(1f, Vector3.Zero));

        Assert.Equal("axis", error.ParamName);
    }

    [Fact]
    public void Curl_noise_needs_an_eddy_size_above_zero()
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => Dust().CurlNoise(1f, size: 0f));

        Assert.Equal("size", error.ParamName);
    }

    [Fact]
    public void ToString_lists_the_forces()
    {
        string text = Dust().CurlNoise(2f).Attract(Vector3.UnitY, 3f).Vortex(0.25f).ToString();

        Assert.Contains("CurlNoise { Strength = 2, Size = 1 }", text);
        Assert.Contains("Attract { Point = <0, 1, 0>, Strength = 3 }", text);
        Assert.Contains("Vortex { TurnsPerSecond = 0.25, Axis = <0, 1, 0> }", text);
    }

    [Fact]
    public void ToString_writes_numbers_the_same_way_in_every_language()
    {
        var original = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("sv-SE");
        try
        {
            var emitter = new ParticleEmitter(100, 1.5f).Simulated().Vortex(0.25f);
            string text = new ParticleEffect().Add(emitter, delay: 0.5f, offset: new Vector3(0f, 1.5f, 0f)).ToString();

            Assert.Contains("ParticleEmitter 100 x 1.5 s", text);
            Assert.Contains("Vortex { TurnsPerSecond = 0.25, Axis = <0, 1, 0> }", text);
            Assert.Contains("at 0.5 s, <0, 1.5, 0>", text);
            Assert.Equal(new CultureInfo("sv-SE"), CultureInfo.CurrentCulture);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }
}
