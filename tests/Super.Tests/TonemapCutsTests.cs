using Rendition;

namespace Super.Tests;

public class TonemapCutsTests
{
    [Fact]
    public void Every_part_is_left_out_with_no_screen_effects()
    {
        Assert.Equal(TonemapParts.None, TonemapCuts.Kept(default));
    }

    [Fact]
    public void Each_amount_above_none_keeps_its_own_part()
    {
        Assert.Equal(TonemapParts.Aberration, TonemapCuts.Kept(new ScreenEffects { ChromaticAberration = 0.01f }));
        Assert.Equal(TonemapParts.SpeedBlur, TonemapCuts.Kept(new ScreenEffects { SpeedBlur = 0.5f }));
        Assert.Equal(TonemapParts.Soften, TonemapCuts.Kept(new ScreenEffects { Blur = 1f }));
    }

    [Fact]
    public void An_amount_below_none_or_not_a_number_leaves_its_part_out_as_the_shader_does()
    {
        // The shader runs a part only for an amount above 0, and NaN is above nothing.
        Assert.Equal(TonemapParts.None, TonemapCuts.Kept(new ScreenEffects { ChromaticAberration = -1f, SpeedBlur = float.NaN, Blur = -0.5f }));
    }

    [Fact]
    public void The_constants_are_1_for_a_part_kept_and_0_for_one_left_out_by_id()
    {
        Assert.Equal([0u, 1u, 1u], TonemapCuts.Constants(TonemapParts.SpeedBlur | TonemapParts.Soften));
    }
}
