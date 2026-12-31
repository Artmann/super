using Super.Testing;

namespace Super.Tests;

public class SceneTransitionTests
{
    /// <summary>Runs <see cref="During"/> in every Update, with the tick, at 30 ticks a second.</summary>
    private sealed class Gate(Scenes scenes, Transitions transitions, GameTime time, GameStats stats) : IGame
    {
        public GameStats Stats => stats;

        public Action<Gate, long>? During { get; set; }

        public Scenes Scenes => scenes;

        public Transitions Transitions => transitions;

        public List<(string Name, long Tick)> Builds { get; } = [];

        public void Update(GameTime gameTime) => During?.Invoke(this, gameTime.Tick);

        /// <summary>A build that notes its name and the tick it ran at the end of.</summary>
        public Action<Scene> Build(string name) => _ => Builds.Add((name, time.Tick));
    }

    private static HeadlessRun<Gate> Start(Action<Gate, long> during)
    {
        var run = HeadlessGame.Create<Gate>(1);
        run.Game.During = during;
        return run;
    }

    [Fact]
    public void A_fade_swaps_the_scene_at_the_end_of_its_cut_tick()
    {
        using var run = Start((game, tick) =>
        {
            if (tick == 10)
            {
                game.Scenes.Go(game.Build("crypt"), Transition.Fade(1f));
            }
        });

        run.Ticks(25);
        Assert.Empty(run.Game.Builds);

        // Ticks run 1/30 s apart, so half a second after tick 10 is tick 25.
        run.Ticks(1);
        Assert.Equal([("crypt", 25L)], run.Game.Builds);
    }

    [Fact]
    public void A_rebuild_with_a_fade_builds_the_same_scene_again_at_the_cut()
    {
        using var run = Start((game, tick) =>
        {
            if (tick == 2)
            {
                game.Scenes.Go(game.Build("crypt"));
            }

            if (tick == 10)
            {
                game.Scenes.Rebuild(Transition.Fade(1f));
            }
        });

        run.Ticks(25);
        Assert.Equal([("crypt", 2L)], run.Game.Builds);
        Assert.True(run.Game.Scenes.IsChanging);

        // Half a second after tick 10 is tick 25, as for a Go.
        run.Ticks(1);
        Assert.Equal([("crypt", 2L), ("crypt", 25L)], run.Game.Builds);
    }

    [Fact]
    public void A_wipe_swaps_at_once_and_holds_the_old_picture()
    {
        using var run = Start((game, tick) =>
        {
            if (tick == 10)
            {
                game.Scenes.Go(game.Build("crypt"), Transition.Wipe(1f));
            }
        });
        run.Ticks(10);
        run.Frame(0f);
        int before = run.Transition.Hold;

        run.Ticks(1);
        run.Frame(0f);

        Assert.Equal([("crypt", 10L)], run.Game.Builds);
        Assert.Equal(before + 1, run.Transition.Hold);
        Assert.Equal(Rendition.TransitionStyle.Wipe, run.Transition.Style);
    }

    [Fact]
    public void A_second_Go_during_the_fade_replaces_the_first_and_keeps_the_fade()
    {
        var fade = Transition.Fade(1f);
        Transition? playingAfterFirst = null;
        using var run = Start((game, tick) =>
        {
            if (tick == 10)
            {
                game.Scenes.Go(game.Build("crypt"), fade);
                playingAfterFirst = game.Transitions.Playing;
            }

            if (tick == 15)
            {
                game.Scenes.Go(game.Build("tower"), Transition.Fade(3f));
            }
        });

        run.Ticks(20);
        Assert.Same(fade, playingAfterFirst);
        Assert.Same(fade, run.Game.Transitions.Playing);

        run.Ticks(10);
        Assert.Equal([("tower", 25L)], run.Game.Builds);
    }

    [Fact]
    public void A_fade_stopped_early_still_swaps_at_the_end_of_the_tick()
    {
        int builtDuringStop = -1;
        using var run = Start((game, tick) =>
        {
            if (tick == 10)
            {
                game.Scenes.Go(game.Build("crypt"), Transition.Fade(1f));
            }

            if (tick == 12)
            {
                game.Transitions.Stop();
                builtDuringStop = game.Builds.Count;
            }
        });

        run.Ticks(13);

        Assert.Equal(0, builtDuringStop);
        Assert.Equal([("crypt", 12L)], run.Game.Builds);
    }

    [Fact]
    public void IsChanging_is_true_until_the_fade_ends()
    {
        using var run = Start((game, tick) =>
        {
            if (tick == 10)
            {
                game.Scenes.Go(game.Build("crypt"), Transition.Fade(1f));
            }
        });

        run.Ticks(10);
        Assert.False(run.Scenes.IsChanging);

        // Past the cut at tick 25, the fade is still coming back in.
        run.Ticks(20);
        Assert.Single(run.Game.Builds);
        Assert.True(run.Scenes.IsChanging);

        // A second after tick 10 is tick 40, and the tick after it sees the fade finished.
        run.Ticks(12);
        Assert.False(run.Scenes.IsChanging);
    }

    [Fact]
    public void IsChanging_is_true_from_Go_until_the_swap_without_a_transition()
    {
        using var run = HeadlessGame.Create<Gate>(1);

        run.Scenes.Go(run.Game.Build("crypt"));
        Assert.True(run.Scenes.IsChanging);

        run.Ticks(1);
        Assert.False(run.Scenes.IsChanging);
    }

    private static HeadlessRun<Gate> StartLoad(List<string> said, float maxWait = 10f)
    {
        var run = Start((game, tick) =>
        {
            if (tick == 10)
            {
                game.Scenes.Load(game.Build("crypt"), Transition.Fade(1f), maxWait);
            }
        });
        run.Game.Scenes.Loading.OnStarted(() => said.Add("started"));
        run.Game.Scenes.Loading.OnDone(() => said.Add("loaded"));
        return run;
    }

    [Fact]
    public void A_load_keeps_its_cover_until_the_content_is_in()
    {
        var said = new List<string>();
        using var run = StartLoad(said);
        run.HoldLoading();

        // The cut is at tick 25, as for a Go, and the fade alone would be over by tick 41.
        run.Ticks(60);
        Assert.Equal([("crypt", 25L)], run.Game.Builds);
        Assert.True(run.Game.Scenes.Loading.IsActive);
        Assert.NotNull(run.Game.Transitions.Playing);
        Assert.Equal(["started"], said);

        run.FinishLoading();
        run.Ticks(1);
        Assert.False(run.Game.Scenes.Loading.IsActive);
        Assert.Equal(1f, run.Game.Scenes.Loading.Progress);
        Assert.Equal(["started", "loaded"], said);

        // The half of the fade that was left plays now: 15 ticks to come in, and one to end.
        run.Ticks(14);
        Assert.True(run.Game.Scenes.IsChanging);
        run.Ticks(3);
        Assert.False(run.Game.Scenes.IsChanging);
    }

    [Fact]
    public void A_load_with_nothing_to_wait_for_takes_as_long_as_a_fade()
    {
        var said = new List<string>();
        using var run = StartLoad(said);

        run.Ticks(25);
        Assert.Equal(["started"], said);

        run.Ticks(1);
        Assert.Equal(["started", "loaded"], said);
        run.Ticks(17);
        Assert.False(run.Game.Scenes.IsChanging);
    }

    [Fact]
    public void A_load_shows_the_scene_anyway_after_its_longest_wait()
    {
        var said = new List<string>();
        using var run = StartLoad(said, maxWait: 1f);
        run.HoldLoading();

        // Swapped at the end of tick 26, then a second is 30 ticks.
        run.Ticks(50);
        Assert.True(run.Game.Scenes.Loading.IsActive);

        run.Ticks(10);
        Assert.False(run.Game.Scenes.Loading.IsActive);
        Assert.Equal(["started", "loaded"], said);
    }

    [Fact]
    public void A_load_takes_only_a_fade_for_its_cover()
    {
        using var run = Start((_, _) => { });

        var thrown = Assert.Throws<ArgumentException>(() => run.Game.Scenes.Load(run.Game.Build("crypt"), Transition.Wipe(1f)));

        Assert.StartsWith("A load is covered by a fade", thrown.Message);
    }

    [Fact]
    public void A_load_in_a_window_waits_for_two_settled_frames_of_the_new_scene()
    {
        var said = new List<string>();
        using var run = StartLoad(said);
        var stats = run.Game.Stats;

        // A window has drawn frames, and the old scene's lighting was settled.
        stats.LightingChecks = 100;
        run.Ticks(40);
        Assert.True(run.Game.Scenes.Loading.IsActive);

        // One frame of the new scene, with light still arriving, then a settled one: too few to trust yet.
        stats.LightingChecks = 101;
        stats.LightingSettled = false;
        run.Ticks(5);
        stats.LightingSettled = true;
        run.Ticks(5);
        Assert.True(run.Game.Scenes.Loading.IsActive);

        stats.LightingChecks = 102;
        stats.LightingSettled = false;
        run.Ticks(5);
        Assert.True(run.Game.Scenes.Loading.IsActive);

        stats.LightingSettled = true;
        run.Ticks(1);
        Assert.False(run.Game.Scenes.Loading.IsActive);
    }
}
