using System.Numerics;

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

        Assert.StartsWith("A buffer of 160 bytes holds from 1 to 2 placings of 80 bytes, not 3.", tooMany.Message);
        Assert.Equal(1, inputs.PlacedModels.Items.Length);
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
    public void Placed_models_last_one_frame()
    {
        var view = new View();
        view.Begin(0f);
        view.Effects.ShaderInputs.Placed(ModelRef.Cube, new ShaderBuffer(80), 1, Vector3.Zero, 1f, new Vector3(1f, 0f, 0f));

        view.Begin(0.1f);

        Assert.Equal(0, view.Effects.ShaderInputs.PlacedModels.Items.Length);
    }

    [Fact]
    public void At_most_64_placed_models_fit_in_a_frame()
    {
        var inputs = new View().Effects.ShaderInputs;
        var placings = new ShaderBuffer(80);
        for (int i = 0; i < 64; i++)
        {
            inputs.Placed(ModelRef.Cube, placings, 1, Vector3.Zero, 1f);
        }

        var error = Assert.Throws<InvalidOperationException>(() => inputs.Placed(ModelRef.Cube, placings, 1, Vector3.Zero, 1f));

        Assert.Equal("At most 64 placed models fit in a frame.", error.Message);
    }
}
