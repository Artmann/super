using System.Globalization;
using Rendition;
using Rendition.Passes;

namespace Super.Tests;

/// <summary>Motion blur: what it draws for a frame's settings, how it eases between two looks and what a view refuses.</summary>
public class MotionBlurTests
{
    private static PostSettings Blurred(MotionBlurSettings blur) => new() { Lens = { MotionBlur = blur } };

    [Fact]
    public void A_view_that_never_asked_blurs_with_a_half_open_shutter()
    {
        var blur = MotionBlurConstants.For(default, RenderEffects.None, 1280, 720);

        Assert.NotNull(blur);
        Assert.Equal(0.5f, blur.Value.Shutter, 1e-6f);
    }

    [Fact]
    public void A_quarter_turn_shutter_streaks_a_quarter_of_the_frame()
    {
        var blur = MotionBlurConstants.For(Blurred(new MotionBlurSettings { ShutterAngle = 90f }), RenderEffects.None, 1280, 720);

        Assert.NotNull(blur);
        Assert.Equal(0.25f, blur.Value.Shutter, 1e-6f);
    }

    [Fact]
    public void The_switch_leaves_motion_blur_out()
    {
        Assert.Null(MotionBlurConstants.For(default, RenderEffects.MotionBlur, 1280, 720));
    }

    [Fact]
    public void A_view_can_turn_its_own_motion_blur_off()
    {
        Assert.Null(MotionBlurConstants.For(Blurred(new MotionBlurSettings { Off = true }), RenderEffects.None, 1280, 720));
    }

    [Fact]
    public void A_shutter_angle_a_view_would_refuse_draws_no_blur()
    {
        Assert.Null(MotionBlurConstants.For(
            Blurred(new MotionBlurSettings { ShutterAngle = float.NaN }), RenderEffects.None, 1280, 720));
    }

    [Theory]
    [InlineData(1280, 48)]
    [InlineData(1920, 72)]
    [InlineData(100, 8)]
    public void A_tile_is_as_many_8_pixel_blocks_as_fit_in_4_percent_of_the_width_and_a_streak_two_tiles(int width, int tile)
    {
        // 4% of 1280 is 51.2, which holds 6 tiles of 8; of 1920 is 76.8, which holds 9; a tiny picture still gets one.
        var blur = MotionBlurConstants.For(default, RenderEffects.None, width, 720);

        Assert.NotNull(blur);
        Assert.Equal(tile, blur.Value.TileSize);
        Assert.Equal(2 * tile, blur.Value.MaxLength);
    }

    [Fact]
    public void Objects_only_leaves_the_camera_s_own_motion_sharp()
    {
        var blur = MotionBlurConstants.For(Blurred(new MotionBlurSettings { ObjectsOnly = true }), RenderEffects.None, 1280, 720);

        Assert.NotNull(blur);
        Assert.Equal(1f, blur.Value.ObjectsOnly);
        Assert.Equal(0f, MotionBlurConstants.For(default, RenderEffects.None, 1280, 720)!.Value.ObjectsOnly);
    }

    [Fact]
    public void Easing_from_the_default_shutter_mixes_from_180_degrees()
    {
        var halfway = MotionBlurSettings.Lerp(default, new MotionBlurSettings { ShutterAngle = 360f }, 0.5f);

        Assert.Equal(270f, halfway.ShutterAngle, 1e-4f);
    }

    [Fact]
    public void Easing_into_a_blur_that_is_off_turns_it_off_halfway()
    {
        var off = new MotionBlurSettings { Off = true };

        Assert.False(MotionBlurSettings.Lerp(default, off, 0.4f).Off);
        Assert.True(MotionBlurSettings.Lerp(default, off, 0.6f).Off);
    }

    [Fact]
    public void A_finish_eases_its_motion_blur()
    {
        var to = new PostSettings { Lens = { MotionBlur = new MotionBlurSettings { ShutterAngle = 90f } } };

        var halfway = PostSettings.Lerp(default, to, 0.5f);

        Assert.Equal(135f, halfway.Lens.MotionBlur.ShutterAngle, 1e-4f);
    }

    [Theory]
    [InlineData(-1f, "The motion blur's shutter angle must be from 0 to 360 degrees, with 0 for the default of 180, but it is -1.")]
    [InlineData(400.5f, "The motion blur's shutter angle must be from 0 to 360 degrees, with 0 for the default of 180, but it is 400.5.")]
    [InlineData(float.NaN, "The motion blur's shutter angle must be from 0 to 360 degrees, with 0 for the default of 180, but it is NaN.")]
    public void A_view_refuses_a_shutter_angle_out_of_range_with_what_it_must_be(float angle, string message)
    {
        var original = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("sv-SE");
        try
        {
            var view = new View();

            var error = Assert.Throws<ArgumentOutOfRangeException>(
                () => view.Effects.Finish(Blurred(new MotionBlurSettings { ShutterAngle = angle })));

            Assert.Equal($"{message} (Parameter 'settings')", error.Message);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }
}
