using System.Globalization;
using Rendition;
using Rendition.Passes;

namespace Super.Tests;

/// <summary>The tilt-shift miniature look: a sharp band across the picture, with the blur growing above and below it.</summary>
public class TiltShiftTests
{
    private static PostSettings Tilted(TiltShiftSettings tilt) => new() { Lens = new LensSettings { TiltShift = tilt } };

    [Fact]
    public void A_tilt_shift_blurs_without_an_open_aperture()
    {
        var lens = DepthOfFieldConstants.For(Tilted(new TiltShiftSettings { Blur = 0.01f }), RenderEffects.None, 1600, 1000);

        Assert.NotNull(lens);
    }

    [Fact]
    public void The_blur_reaches_its_size_at_the_top_and_bottom_of_a_centred_band()
    {
        // The default band is a fifth of the picture, so its edges are 0.1 from the middle and the top is 0.4 beyond
        // them. A blur of 0.01 of 1000 pixels is 10 pixels there, so it grows by 10 / 0.4 = 25 pixels for each picture
        // height beyond the band.
        var lens = DepthOfFieldConstants.For(Tilted(new TiltShiftSettings { Blur = 0.01f }), RenderEffects.None, 1600, 1000);

        Assert.NotNull(lens);
        Assert.Equal(0.5f, lens.Value.TiltCenter, 1e-5f);
        Assert.Equal(0.1f, lens.Value.TiltHalfWidth, 1e-5f);
        Assert.Equal(25f, lens.Value.TiltPixels, 1e-3f);
    }

    [Fact]
    public void A_wider_band_grows_its_blur_faster_to_reach_the_same_size_at_the_edges()
    {
        // A band half the picture high leaves 0.25 beyond each edge, so 10 pixels takes 10 / 0.25 = 40 a height.
        var lens = DepthOfFieldConstants.For(
            Tilted(new TiltShiftSettings { Blur = 0.01f, Width = 0.5f }), RenderEffects.None, 1600, 1000);

        Assert.NotNull(lens);
        Assert.Equal(0.25f, lens.Value.TiltHalfWidth, 1e-5f);
        Assert.Equal(40f, lens.Value.TiltPixels, 1e-3f);
    }

    [Fact]
    public void Moving_the_band_up_moves_it_towards_the_top_of_the_picture()
    {
        // The picture's rows count down from the top, so a band 0.2 above the middle sits 0.3 down.
        var lens = DepthOfFieldConstants.For(
            Tilted(new TiltShiftSettings { Blur = 0.01f, Center = 0.2f }), RenderEffects.None, 1600, 1000);

        Assert.NotNull(lens);
        Assert.Equal(0.3f, lens.Value.TiltCenter, 1e-5f);
    }

    [Fact]
    public void The_depth_of_field_switch_turns_the_tilt_shift_off_too()
    {
        Assert.Null(DepthOfFieldConstants.For(Tilted(new TiltShiftSettings { Blur = 0.01f }), RenderEffects.DepthOfField, 1600, 1000));
    }

    [Fact]
    public void A_lens_without_a_tilt_shift_leaves_the_band_off()
    {
        var lens = DepthOfFieldConstants.For(
            new PostSettings { Lens = new LensSettings { FocusDistance = 10f, Aperture = 2.8f } }, RenderEffects.None, 1600, 1000);

        Assert.NotNull(lens);
        Assert.Equal(0f, lens.Value.TiltPixels);
    }

    [Theory]
    [InlineData(-0.01f, 0f, 0f, "The tilt-shift blur must be 0 or more, a share of the picture's height, but it is -0.01.")]
    [InlineData(0.01f, 0.6f, 0f, "The tilt-shift band's centre must be from -0.5 at the bottom to 0.5 at the top, but it is 0.6.")]
    [InlineData(0.01f, 0f, 1f, "The tilt-shift band's width must be from 0 to under 1 of the picture's height, but it is 1.")]
    [InlineData(0.01f, 0f, -0.1f, "The tilt-shift band's width must be from 0 to under 1 of the picture's height, but it is -0.1.")]
    public void A_view_refuses_a_tilt_shift_out_of_range_with_what_it_must_be(float blur, float center, float width, string message)
    {
        var original = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("sv-SE");
        try
        {
            var view = new View();

            var error = Assert.Throws<ArgumentOutOfRangeException>(
                () => view.Effects.Finish(Tilted(new TiltShiftSettings { Blur = blur, Center = center, Width = width })));

            Assert.Equal($"{message} (Parameter 'settings')", error.Message);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void Easing_into_a_tilt_shift_grows_the_blur_and_keeps_the_band_where_it_is_going()
    {
        var to = new LensSettings { TiltShift = new TiltShiftSettings { Blur = 0.02f, Center = 0.2f, Width = 0.3f } };

        var halfway = LensSettings.Lerp(default, to, 0.5f);

        Assert.Equal(0.01f, halfway.TiltShift.Blur, 1e-6f);
        Assert.Equal(0.2f, halfway.TiltShift.Center, 1e-6f);
        Assert.Equal(0.3f, halfway.TiltShift.Width, 1e-6f);
    }

    [Fact]
    public void Easing_between_two_bands_moves_and_widens_it()
    {
        var from = new LensSettings { TiltShift = new TiltShiftSettings { Blur = 0.01f, Center = -0.2f, Width = 0.1f } };
        var to = new LensSettings { TiltShift = new TiltShiftSettings { Blur = 0.03f, Center = 0.2f, Width = 0.3f } };

        var halfway = LensSettings.Lerp(from, to, 0.5f);

        Assert.Equal(0.02f, halfway.TiltShift.Blur, 1e-6f);
        Assert.Equal(0f, halfway.TiltShift.Center, 1e-6f);
        Assert.Equal(0.2f, halfway.TiltShift.Width, 1e-6f);
    }
}
