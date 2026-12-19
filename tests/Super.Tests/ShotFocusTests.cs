using System.Globalization;
using System.Numerics;
using Rendition;
using Rendition.Passes;
using Super.Testing;

namespace Super.Tests;

public class ShotFocusTests
{
    private const float Tolerance = 0.001f;

    // At the origin, looking down -z.
    private static readonly Camera Ahead = new(Vector3.Zero, new Vector3(0f, 0f, -10f));

    /// <summary>A game with a lens of its own, focused 3 metres away at f/2, which a cutscene is played over.</summary>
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
            view.Effects.Finish(new PostSettings { Lens = new LensSettings { FocusDistance = 3f, Aperture = 2f } });
        }
    }

    // Plays the cutscene from the next tick, then runs ticks and draws the last tick's frame. A tick is a 30th of a
    // second and the first one is the cutscene's moment 0, so 31 ticks reach a second in.
    private static LensSettings LensAfter(Cutscene cutscene, long ticks)
    {
        using var run = HeadlessGame.Create<Game>(1);
        run.Game.Director.Play(cutscene);
        run.Ticks(ticks);
        run.Frame(1f);
        return run.Lens;
    }

    [Fact]
    public void A_shot_without_a_focus_leaves_the_games_lens()
    {
        var lens = LensAfter(new Cutscene().Then(Shot.Hold(1f, Ahead)), 3);

        Assert.Equal(3f, lens.FocusDistance);
        Assert.Equal(2f, lens.Aperture);
    }

    [Fact]
    public void A_shot_focuses_on_its_subject_at_its_distance_along_the_view()
    {
        // Three metres to the side and eight ahead: eight along the view, not the 8.5 straight to it.
        var shot = Shot.Hold(1f, Ahead).Focus(() => new Vector3(3f, 0f, -8f), aperture: 2.8f, focalLength: 85f);

        var lens = LensAfter(new Cutscene().Then(shot), 3);

        Assert.Equal(8f, lens.FocusDistance, Tolerance);
        Assert.Equal(2.8f, lens.Aperture);
        Assert.Equal(85f, lens.FocalLength);
    }

    [Theory]
    [InlineData(16, 2f)]
    // Halfway through, in dioptres: 1 / ((1/2 + 1/8) / 2) = 3.2, not the 5 of halfway in metres.
    [InlineData(31, 3.2f)]
    [InlineData(61, 8f)]
    public void A_focus_pull_moves_evenly_in_dioptres(long ticks, float expected)
    {
        var shot = Shot.Hold(2f, Ahead)
            .Focus(() => new Vector3(0f, 0f, -2f), aperture: 2f)
            .PullFocus(at: 0.5f, seconds: 1f, () => new Vector3(0f, 0f, -8f), Easing.Linear);

        var lens = LensAfter(new Cutscene().Then(shot), ticks);

        Assert.Equal(expected, lens.FocusDistance, Tolerance);
    }

    [Fact]
    public void A_subject_behind_the_lens_is_focused_just_beyond_it()
    {
        var shot = Shot.Hold(1f, Ahead).Focus(() => new Vector3(0f, 0f, 4f), aperture: 2f, focalLength: 50f);

        var lens = LensAfter(new Cutscene().Then(shot), 3);

        Assert.True(ThinLens.IsValid(lens.FocusDistance, lens.Aperture, lens.FocalLength), $"The focus of {lens.FocusDistance} isn't beyond a 50 mm lens.");
        Assert.True(lens.FocusDistance < 0.1f, $"The focus is {lens.FocusDistance} metres away, not just beyond the lens.");
    }

    [Fact]
    public void A_cut_snaps_the_focus_without_blending()
    {
        var near = Shot.Hold(1.02f, Ahead).Focus(() => new Vector3(0f, 0f, -2f), aperture: 2f);
        var far = Shot.Hold(1f, Ahead).Focus(() => new Vector3(0f, 0f, -8f), aperture: 2f);
        using var run = HeadlessGame.Create<Game>(1);
        run.Game.Director.Play(new Cutscene().Then(near).Then(far));

        // The 32nd tick, at 1.033 seconds, is the first of the second shot, which starts at 1.02.
        run.Ticks(32);
        run.Frame(0.5f);

        Assert.Equal(8f, run.Lens.FocusDistance, Tolerance);
    }

    [Fact]
    public void The_games_lens_comes_back_when_the_cutscene_ends()
    {
        var shot = Shot.Hold(1f, Ahead).Focus(() => new Vector3(0f, 0f, -8f), aperture: 2.8f);

        var lens = LensAfter(new Cutscene().Then(shot), 40);

        Assert.Equal(3f, lens.FocusDistance);
        Assert.Equal(2f, lens.Aperture);
    }

    [Theory]
    [InlineData(0f, 0f, "A shot's aperture must be an f-number above 0, but it is 0. (Parameter 'aperture')")]
    [InlineData(2f, -5f, "A shot's focal length must be 0 for the default or above 0 millimetres, but it is -5. (Parameter 'focalLength')")]
    public void A_shot_refuses_a_lens_that_cant_focus(float aperture, float focalLength, string message)
    {
        using var culture = new CultureScope("sv-SE");

        var error = Assert.Throws<ArgumentOutOfRangeException>(() => Shot.Hold(1f, Ahead).Focus(() => Vector3.Zero, aperture, focalLength));

        Assert.Equal(message, error.Message);
    }

    [Fact]
    public void A_focus_pull_needs_a_focus_to_start_from()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Shot.Hold(1f, Ahead).PullFocus(0f, 0.5f, () => Vector3.Zero));

        Assert.Equal("The shot has no focus to pull from. Set it with Focus first.", error.Message);
    }

    [Theory]
    [InlineData(-0.1f, 0.5f, "A focus pull must start from 0 seconds into the shot, but it starts at -0.1. (Parameter 'at')")]
    [InlineData(0.5f, 0f, "A focus pull must last more than 0 seconds, but it lasts 0. (Parameter 'seconds')")]
    [InlineData(0.5f, 0.6f, "A focus pull must end within the shot's 1 seconds, but it ends at 1.1. (Parameter 'seconds')")]
    public void A_focus_pull_must_fit_in_its_shot(float at, float seconds, string message)
    {
        using var culture = new CultureScope("sv-SE");
        var shot = Shot.Hold(1f, Ahead).Focus(() => Vector3.Zero, aperture: 2f);

        var error = Assert.Throws<ArgumentOutOfRangeException>(() => shot.PullFocus(at, seconds, () => Vector3.Zero));

        Assert.Equal(message, error.Message);
    }

    // Sets this thread's culture until disposed, so a message shows whether it formats its numbers invariantly.
    private sealed class CultureScope : IDisposable
    {
        private readonly CultureInfo _original = CultureInfo.CurrentCulture;

        public CultureScope(string name) => CultureInfo.CurrentCulture = new CultureInfo(name);

        public void Dispose() => CultureInfo.CurrentCulture = _original;
    }
}
