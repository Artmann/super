using System.Globalization;
using System.Numerics;
using Rendition;
using Super.Testing;

namespace Super.Tests;

public class ShotShutterTests
{
    private static readonly Camera Ahead = new(Vector3.Zero, new Vector3(0f, 0f, -10f));

    /// <summary>A game with a dirty lens and a shutter of its own, open a quarter turn and focused 3 metres away, which a cutscene is played over.</summary>
    private sealed class Game(Director director) : IGame
    {
        public Director Director => director;

        public void Load()
        {
        }

        public void Update(GameTime time)
        {
        }

        public void Draw(View view)
        {
            view.Camera(new Vector3(7f, 7f, 7f), Vector3.Zero);
            view.Effects.Finish(new PostSettings
            {
                Lens = new LensSettings
                {
                    FocusDistance = 3f,
                    Aperture = 2f,
                    MotionBlur = new MotionBlurSettings { ShutterAngle = 90f },
                    Dirt = new LensDirt(new TextureHandle(5), 0.5f),
                },
            });
        }
    }

    // Plays the cutscene from the next tick, then runs ticks and draws the last tick's frame.
    private static LensSettings LensAfter(Cutscene cutscene, long ticks)
    {
        using var run = HeadlessGame.Create<Game>(1);
        run.Game.Director.Play(cutscene);
        run.Ticks(ticks);
        run.Frame(1f);
        return run.Lens;
    }

    [Fact]
    public void A_shot_without_a_shutter_keeps_the_games_motion_blur()
    {
        var lens = LensAfter(new Cutscene().Then(Shot.Hold(1f, Ahead)), 3);

        Assert.Equal(90f, lens.MotionBlur.ShutterAngle);
        Assert.False(lens.MotionBlur.Off);
    }

    [Fact]
    public void A_shot_opens_its_own_shutter()
    {
        var lens = LensAfter(new Cutscene().Then(Shot.Hold(1f, Ahead).MotionBlur(270f, objectsOnly: true)), 3);

        Assert.Equal(270f, lens.MotionBlur.ShutterAngle);
        Assert.True(lens.MotionBlur.ObjectsOnly);
        Assert.False(lens.MotionBlur.Off);
    }

    [Fact]
    public void A_shot_with_a_closed_shutter_has_no_motion_blur()
    {
        var lens = LensAfter(new Cutscene().Then(Shot.Hold(1f, Ahead).MotionBlur(0f)), 3);

        Assert.True(lens.MotionBlur.Off);
    }

    [Fact]
    public void A_focus_keeps_the_games_motion_blur_and_lens_dirt()
    {
        var shot = Shot.Hold(1f, Ahead).Focus(() => new Vector3(0f, 0f, -8f), aperture: 2.8f);

        var lens = LensAfter(new Cutscene().Then(shot), 3);

        Assert.Equal(8f, lens.FocusDistance, 0.001f);
        Assert.Equal(90f, lens.MotionBlur.ShutterAngle);
        Assert.Equal(new LensDirt(new TextureHandle(5), 0.5f), lens.Dirt);
    }

    [Fact]
    public void Each_shot_has_its_own_shutter()
    {
        // The 32nd tick, at 1.033 seconds, is the first of the second shot.
        var cutscene = new Cutscene()
            .Then(Shot.Hold(1f, Ahead).MotionBlur(360f))
            .Then(Shot.Hold(1f, Ahead));

        var lens = LensAfter(cutscene, 32);

        Assert.Equal(90f, lens.MotionBlur.ShutterAngle);
    }

    [Fact]
    public void The_games_motion_blur_comes_back_when_the_cutscene_ends()
    {
        var lens = LensAfter(new Cutscene().Then(Shot.Hold(1f, Ahead).MotionBlur(360f)), 40);

        Assert.Equal(90f, lens.MotionBlur.ShutterAngle);
    }

    [Theory]
    [InlineData(-1f, "A shot's shutter opens from 0 to 360 degrees, but it is -1. (Parameter 'shutterAngle')")]
    [InlineData(360.5f, "A shot's shutter opens from 0 to 360 degrees, but it is 360.5. (Parameter 'shutterAngle')")]
    [InlineData(float.NaN, "A shot's shutter opens from 0 to 360 degrees, but it is NaN. (Parameter 'shutterAngle')")]
    public void A_shot_refuses_a_shutter_past_a_full_turn(float angle, string message)
    {
        var original = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("sv-SE");
        try
        {
            var error = Assert.Throws<ArgumentOutOfRangeException>(() => Shot.Hold(1f, Ahead).MotionBlur(angle));

            Assert.Equal(message, error.Message);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }
}
