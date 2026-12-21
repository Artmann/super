using System.Numerics;
using Rendition;
using Rendition.Passes;

namespace Super.Tests;

public class FinishCutsTests
{
    [Fact]
    public void Both_parts_are_left_out_with_no_transition_or_split()
    {
        Assert.Equal(FinishParts.None, FinishCuts.Kept(TransitionConstants.From(default)));
    }

    [Fact]
    public void A_fade_needs_no_held_picture()
    {
        var fade = new ScreenTransition { Style = TransitionStyle.Fade, Amount = 0.5f };

        Assert.Equal(FinishParts.None, FinishCuts.Kept(TransitionConstants.From(fade)));
    }

    [Theory]
    [InlineData(TransitionStyle.Dissolve)]
    [InlineData(TransitionStyle.Wipe)]
    [InlineData(TransitionStyle.Iris)]
    public void A_transition_that_shows_the_held_picture_keeps_its_blend(TransitionStyle style)
    {
        var moving = new ScreenTransition { Style = style, Amount = 0.5f };

        Assert.Equal(FinishParts.HeldBlend, FinishCuts.Kept(TransitionConstants.From(moving)));
    }

    [Fact]
    public void A_split_that_shows_keeps_the_split()
    {
        var split = new SplitSettings { Edge = 0.5f, DividerColor = Vector3.One };

        Assert.Equal(FinishParts.Split, FinishCuts.Kept(TransitionConstants.From(default, split)));
    }

    [Fact]
    public void A_scene_the_renderer_resizes_to_the_window_keeps_the_resize()
    {
        var resized = TransitionConstants.From(default);
        resized.Style.Z = 1f;

        Assert.Equal(FinishParts.Resize, FinishCuts.Kept(resized));
    }

    [Fact]
    public void The_constants_are_1_for_a_part_kept_and_0_for_one_left_out_by_id()
    {
        Assert.Equal([0u, 1u, 1u], FinishCuts.Constants(FinishParts.HeldBlend | FinishParts.Resize));
    }
}
