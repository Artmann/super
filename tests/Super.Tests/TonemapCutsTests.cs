using Rendition;

namespace Super.Tests;

public class TonemapCutsTests
{
    [Fact]
    public void Every_part_is_left_out_with_a_plain_finish()
    {
        Assert.Equal(TonemapParts.None, TonemapCuts.Kept(default));
    }

    [Fact]
    public void Each_amount_above_none_keeps_its_own_part()
    {
        Assert.Equal(TonemapParts.LensDirt, TonemapCuts.Kept(new PostSettings { Lens = new() { Dirt = new LensDirt(new TextureHandle(3), 0.5f) } }));
        Assert.Equal(TonemapParts.Aberration, TonemapCuts.Kept(new PostSettings { Screen = new() { ChromaticAberration = 0.01f } }));
        Assert.Equal(TonemapParts.SpeedBlur, TonemapCuts.Kept(new PostSettings { Screen = new() { SpeedBlur = 0.5f } }));
        Assert.Equal(TonemapParts.Soften, TonemapCuts.Kept(new PostSettings { Screen = new() { Blur = 1f } }));
    }

    [Fact]
    public void An_amount_below_none_or_not_a_number_leaves_its_part_out_as_the_shader_does()
    {
        // The shader runs a part only for an amount above 0, and NaN is above nothing.
        Assert.Equal(TonemapParts.None, TonemapCuts.Kept(new PostSettings { Screen = new() { ChromaticAberration = -1f, SpeedBlur = float.NaN, Blur = -0.5f } }));
    }

    [Fact]
    public void The_constants_are_1_for_a_part_kept_and_0_for_one_left_out_by_id()
    {
        Assert.Equal([0u, 1u, 1u, 0u], TonemapCuts.Constants(TonemapParts.SpeedBlur | TonemapParts.Soften));
    }
}
