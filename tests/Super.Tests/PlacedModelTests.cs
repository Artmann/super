using System.Numerics;
using Rendition;

namespace Super.Tests;

public sealed class PlacedModelTests
{
    [Fact]
    public void A_placed_model_draws_from_one_copy_to_as_many_as_its_buffer_holds()
    {
        var inputs = new View().Effects.ShaderInputs;
        var placings = new ShaderBuffer(160);

        inputs.Placed(ModelRef.Cube, placings, 2, Vector3.Zero, 1f);
        var tooMany = Assert.Throws<ArgumentOutOfRangeException>(() => inputs.Placed(ModelRef.Cube, placings, 3, Vector3.Zero, 1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => inputs.Placed(ModelRef.Cube, placings, 0, Vector3.Zero, 1f));

        Assert.StartsWith("A buffer of 160 bytes holds 2 placings of 80 bytes, so 3 from placing 0 don't fit.", tooMany.Message);
        Assert.Equal(1, inputs.PlacedModels.Items.Length);
    }

    [Fact]
    public void A_placed_range_must_fit_in_its_buffer()
    {
        var inputs = new View().Effects.ShaderInputs;
        var placings = new ShaderBuffer(240);

        inputs.Placed(ModelRef.Cube, placings, 2, Vector3.Zero, 1f, first: 1);
        var past = Assert.Throws<ArgumentOutOfRangeException>(() => inputs.Placed(ModelRef.Cube, placings, 2, Vector3.Zero, 1f, first: 2));
        Assert.Throws<ArgumentOutOfRangeException>(() => inputs.Placed(ModelRef.Cube, placings, 1, Vector3.Zero, 1f, first: -1));

        Assert.StartsWith("A buffer of 240 bytes holds 3 placings of 80 bytes, so 2 from placing 2 don't fit.", past.Message);
        Assert.Equal(1, inputs.PlacedModels.Items[0].First);
    }

    [Fact]
    public void A_placed_model_needs_finite_bounds()
    {
        var inputs = new View().Effects.ShaderInputs;
        var placings = new ShaderBuffer(80);

        var negative = Assert.Throws<ArgumentOutOfRangeException>(() => inputs.Placed(ModelRef.Cube, placings, 1, Vector3.Zero, -1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => inputs.Placed(ModelRef.Cube, placings, 1, new Vector3(float.NaN), 1f));

        Assert.StartsWith("The bounds need a finite middle and a radius of 0 or more.", negative.Message);
    }

    [Fact]
    public void A_placed_model_s_fade_must_end_after_it_starts()
    {
        var inputs = new View().Effects.ShaderInputs;
        var placings = new ShaderBuffer(80);

        var backwards = Assert.Throws<ArgumentOutOfRangeException>(
            () => inputs.Placed(ModelRef.Cube, placings, 1, Vector3.Zero, 1f, fade: new DistanceFade(60f, 50f)));
        inputs.Placed(ModelRef.Cube, placings, 1, Vector3.Zero, 1f, fade: new DistanceFade(50f, 60f));

        Assert.StartsWith("A placed model's fade distance end 50 must not be before its start 60.", backwards.Message);
        Assert.Equal(new DistanceFade(50f, 60f), inputs.PlacedModels.Items[0].Look.Fade);
    }

    [Fact]
    public void Placed_models_last_one_frame()
    {
        var view = new View();
        view.Begin(0f);
        view.Effects.ShaderInputs.Placed(ModelRef.Cube, new ShaderBuffer(80), 1, Vector3.Zero, 1f, new Vector3(1f, 0f, 0f));

        view.Begin(0.1f);

        Assert.Equal(0, view.Effects.ShaderInputs.PlacedModels.Items.Length);
    }

    [Fact]
    public void A_shader_held_still_is_held_for_one_frame()
    {
        var view = new View();
        view.Begin(0f);
        view.Effects.ShaderInputs.Still(new ShaderRef(3));
        Assert.Equal([new ShaderRef(3)], view.Effects.ShaderInputs.Held.Items.ToArray());

        view.Begin(0.1f);

        Assert.Equal(0, view.Effects.ShaderInputs.Held.Items.Length);
    }

    [Fact]
    public void A_shader_held_still_twice_in_a_frame_is_held_once()
    {
        var inputs = new View().Effects.ShaderInputs;

        inputs.Still(new ShaderRef(3));
        inputs.Still(new ShaderRef(4));
        inputs.Still(new ShaderRef(3));

        Assert.Equal([new ShaderRef(3), new ShaderRef(4)], inputs.Held.Items.ToArray());
    }

    [Fact]
    public void Placings_match_the_shader_and_only_changed_copies_need_writing()
    {
        var copy = new Placing(Matrix4x4.CreateTranslation(1, 2, 3), new Vector4(4, 5, 6, 7));
        ReadOnlySpan<Placing> copies = [copy];
        var words = System.Runtime.InteropServices.MemoryMarshal.Cast<Placing, float>(copies);
        Assert.Equal(Placing.Size, words.Length * sizeof(float));
        Assert.Equal(new float[] { 1, 2, 3, 1, 4, 5, 6, 7 }, words[12..].ToArray());

        using var buffer = new ShaderBuffer(200 * Placing.Size);
        buffer.Write(199 * Placing.Size, copies);
        Assert.Equal((199 * Placing.Size, 200 * Placing.Size), Assert.Single(buffer.Unsent));
    }

    [Fact]
    public void At_most_256_placed_models_fit_in_a_frame()
    {
        var inputs = new View().Effects.ShaderInputs;
        var placings = new ShaderBuffer(80);
        for (int i = 0; i < 256; i++)
        {
            inputs.Placed(ModelRef.Cube, placings, 1, Vector3.Zero, 1f);
        }

        var error = Assert.Throws<InvalidOperationException>(() => inputs.Placed(ModelRef.Cube, placings, 1, Vector3.Zero, 1f));

        Assert.Equal("At most 256 placed models fit in a frame.", error.Message);
    }
}
