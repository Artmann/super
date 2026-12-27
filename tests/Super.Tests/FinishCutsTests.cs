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

    [Fact]
    public void The_finish_only_copies_a_plain_picture_drawn_without_the_dither()
    {
        Assert.True(OnlyCopies(default));
        Assert.False(FinishCuts.OnlyCopies(default, RenderEffects.None, TransitionConstants.From(default)));
    }

    [Fact]
    public void The_tonemaps_own_effects_leave_the_finish_nothing_to_do()
    {
        Assert.True(OnlyCopies(new PostSettings
        {
            Bloom = 0.5f, Contrast = 0.2f, Screen = new() { ChromaticAberration = 1f, SpeedBlur = 1f, Blur = 1f },
        }));
    }

    public static TheoryData<string, PostSettings> LastTouches() => new()
    {
        { "sharpening", new PostSettings { Sharpen = 0.1f } },
        { "vignette", new PostSettings { Vignette = 0.1f } },
        { "grain", new PostSettings { Grain = 0.1f } },
        { "flash", new PostSettings { Screen = new() { Flash = 0.1f } } },
        { "fade", new PostSettings { Screen = new() { Fade = 0.1f } } },
        { "desaturation", new PostSettings { Screen = new() { Desaturate = 0.1f } } },
        { "edge tint", new PostSettings { Screen = new() { EdgeTint = new EdgeTint(Vector3.UnitX, 0.1f) } } },
        { "second edge tint", new PostSettings { Screen = new() { SecondEdgeTint = new EdgeTint(Vector3.UnitX, 0.1f) } } },
        { "paper", new PostSettings { Screen = new() { Canvas = new TextureHandle(3), CanvasStrength = 0.1f } } },
    };

    [Theory]
    [MemberData(nameof(LastTouches))]
    public void Any_last_touch_needs_the_finish(string touch, PostSettings post)
    {
        Assert.False(OnlyCopies(post), $"The {touch} would be lost.");
    }

    [Fact]
    public void A_last_touch_switched_off_does_not_need_the_finish()
    {
        var post = new PostSettings { Sharpen = 1f, Vignette = 1f, Grain = 1f, Screen = new() { Flash = 1f } };
        var off = RenderEffects.Dither | RenderEffects.Sharpening | RenderEffects.Vignette | RenderEffects.Grain | RenderEffects.Flashes;

        Assert.True(FinishCuts.OnlyCopies(new PictureSettings { Post = post }, off, TransitionConstants.From(default)));
    }

    [Fact]
    public void Retro_pixels_and_shades_need_the_finish()
    {
        Assert.False(FinishCuts.OnlyCopies(new PictureSettings { Retro = new() { PixelSize = 4f } }, RenderEffects.Dither, TransitionConstants.From(default)));
        Assert.False(FinishCuts.OnlyCopies(new PictureSettings { Retro = new() { Levels = 8 } }, RenderEffects.Dither, TransitionConstants.From(default)));
    }

    [Theory]
    [InlineData(TransitionStyle.Fade)]
    [InlineData(TransitionStyle.Dissolve)]
    [InlineData(TransitionStyle.Wipe)]
    [InlineData(TransitionStyle.Iris)]
    public void Every_transition_needs_the_finish(TransitionStyle style)
    {
        var moving = TransitionConstants.From(new ScreenTransition { Style = style, Amount = 0.5f });

        Assert.False(FinishCuts.OnlyCopies(default, RenderEffects.Dither, moving));
    }

    [Fact]
    public void A_split_needs_the_finish()
    {
        var split = TransitionConstants.From(default, new SplitSettings { Edge = 0.5f, DividerColor = Vector3.One });

        Assert.False(FinishCuts.OnlyCopies(default, RenderEffects.Dither, split));
    }

    private static bool OnlyCopies(in PostSettings post) =>
        FinishCuts.OnlyCopies(new PictureSettings { Post = post }, RenderEffects.Dither, TransitionConstants.From(default));
}
