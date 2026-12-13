using System.Numerics;
using Rendition;

namespace Super.Tests;

public class PictureLookTests
{
    [Fact]
    public void A_high_quality_picture_leaves_out_nothing_the_window_draws()
    {
        Assert.Equal(RenderEffects.None, PictureShots.Leaves(PictureQuality.High));
    }

    [Fact]
    public void Each_lower_quality_leaves_out_all_the_one_above_does_and_more()
    {
        var medium = PictureShots.Leaves(PictureQuality.Medium);
        var low = PictureShots.Leaves(PictureQuality.Low);
        var lowest = PictureShots.Leaves(PictureQuality.Lowest);

        Assert.True(medium.HasFlag(RenderEffects.ScreenBounce) && medium.HasFlag(RenderEffects.Reflections), $"Medium leaves out {medium}.");
        Assert.True(low.HasFlag(medium) && low != medium, $"Low leaves out {low}.");
        Assert.True(low.HasFlag(RenderEffects.AmbientOcclusion), $"Low leaves out {low}.");
        Assert.True(lowest.HasFlag(low) && lowest != low, $"Lowest leaves out {lowest}.");
        Assert.True(lowest.HasFlag(RenderEffects.AntiAliasing) && lowest.HasFlag(RenderEffects.Bloom), $"Lowest leaves out {lowest}.");
    }

    [Fact]
    public void Even_the_lowest_quality_keeps_the_suns_shadow()
    {
        var lowest = PictureShots.Leaves(PictureQuality.Lowest);

        Assert.False(lowest.HasFlag(RenderEffects.SunShadows), $"Lowest leaves out {lowest}.");
    }

    [Fact]
    public void A_quality_that_isnt_one_is_refused()
    {
        var problem = Assert.Throws<ArgumentOutOfRangeException>(() => PictureShots.Leaves((PictureQuality)9));

        Assert.StartsWith("That isn't a picture quality.", problem.Message);
    }

    [Fact]
    public void A_picture_keeps_the_games_grade_without_the_windows_vignette_grain_and_screen()
    {
        var game = new ViewLook
        {
            Finish = new PostSettings { Contrast = 0.2f, Vignette = 0.3f, Grain = 0.1f, Sharpen = 0.4f, Screen = new ScreenEffects { Fade = 0.5f } },
            Screen = new ScreenEffects { Fade = 1f },
        };

        var finish = PictureShots.Finish(game, default);

        Assert.Equal((0.2f, 0f, 0f, 0.4f), (finish.Post.Contrast, finish.Post.Vignette, finish.Post.Grain, finish.Post.Sharpen));
        Assert.Equal(0f, finish.Post.Screen.Fade);
    }

    [Fact]
    public void A_pictures_look_lays_its_grade_and_retro_pixels_over_the_games()
    {
        var game = new ViewLook { Finish = new PostSettings { Contrast = 0.2f, Vignette = 0.3f } };
        var look = new ArtLook
        {
            Finish = new PostSettings { Contrast = 0.1f, Vignette = 0.5f },
            Retro = new RetroSettings { PixelSize = 3 },
        };

        var finish = PictureShots.Finish(game, look);

        // 0.2 + 0.1 contrast; the game's 0.3 vignette is the window's, so only the look's 0.5 is left.
        Assert.Equal(0.3f, finish.Post.Contrast, 5);
        Assert.Equal(0.5f, finish.Post.Vignette, 5);
        Assert.Equal(3f, finish.Retro.PixelSize);
    }

    [Fact]
    public void A_picture_without_a_look_of_its_own_doesnt_take_the_windows()
    {
        var game = new ViewLook { Style = Looks.Noir };

        var finish = PictureShots.Finish(game, default);

        Assert.Equal(0f, finish.Post.Saturation);
    }
}
