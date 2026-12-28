using System.Numerics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Rendition;
using Rendition.Vulkan;
using Super.Testing;
using Super.Ui;

namespace Super.Tests;

/// <summary>
/// Which passes of live play's loop draw a frame while <see cref="GraphicsScreen.DrawOnDemand"/> is on, played with a
/// real game and no window: each pass plays a tick, then asks.
/// </summary>
public class FramesOnDemandTests
{
    /// <summary>A game that stands still, with an interface that is described anew each time it's asked for.</summary>
    private sealed class Still(
        GameDisplay display, GameCapture capture, Content content, World world, Director director, Transitions transitions, SplitScreen split, ArtStyle style,
        DebugDraw debug, Scenes scenes, InnerGames inner) : IGame
    {
        public GameDisplay Display => display;

        public GameCapture Capture => capture;

        public Content Content => content;

        public World World => world;

        public Director Director => director;

        public Transitions Transitions => transitions;

        public SplitScreen Split => split;

        public ArtStyle Style => style;

        public DebugDraw Debug => debug;

        public Scenes Scenes => scenes;

        public InnerGames Inner => inner;

        public string Label { get; set; } = "Still";

        public UiView? Over { get; set; }

        public float Lid { get; set; }

        public bool BreakUi { get; set; }

        /// <summary>An interface made once, for a test that counts what a pass allocates.</summary>
        public UiView? Kept { get; set; }

        public int Updates { get; private set; }

        public int Draws { get; private set; }

        public int Clicks { get; private set; }

        public UiView Ui => BreakUi
            ? throw new InvalidOperationException("Ui broke")
            : Kept ?? new ZStack { new VStack { new Text(Label), new Button("Press", () => Clicks++) }, Over };

        /// <summary>What the next Update does.</summary>
        public Action? Once { get; set; }

        public void Update(GameTime time)
        {
            Updates++;
            Once?.Invoke();
            Once = null;
        }

        public void Draw(View view)
        {
            Draws++;
            view.Animate(1, Lid, seconds: 0.5f);
        }
    }

    private sealed class Empty : IGame
    {
        public void Update(GameTime time)
        {
        }
    }

    /// <summary>What <see cref="WindowPlay"/> does with a pass, at 30 ticks a second and one pass a tick.</summary>
    private sealed class LiveWindow : IDisposable
    {
        public LiveWindow(bool onDemand = true, TextWriter? errors = null, MemoryContent? files = null, TimeProvider? time = null)
        {
            Host = new GameHost<Still>(1, 30, Configure, graphics: new Graphics { Screen = { DrawOnDemand = onDemand } })
            {
                KeepsRunningAfterErrors = errors is not null,
                Errors = errors ?? TextWriter.Null,
            };
            Frames = new FramesOnDemand(Host, Game.Display);

            void Configure(IServiceCollection services)
            {
                if (files is not null)
                {
                    services.AddContentFiles(files);
                }

                if (time is not null)
                {
                    services.AddSingleton(new ReloadStatus(time));
                }
            }
        }

        public GameHost<Still> Host { get; }

        public FramesOnDemand Frames { get; }

        public Still Game => Host.Game;

        public (int Width, int Height) Pixels { get; set; } = (1280, 720);

        public bool Focused { get; set; } = true;

        public bool CatchingUp { get; set; }

        public float SettleSeconds { get; set; }

        /// <summary>What stands in for the renderer's photographs of the reflection probes, one a frame.</summary>
        public Photographs Probes { get; } = new();

        /// <summary>The bytes the passes allocated so far on top of the game's own ticks and frames.</summary>
        public long Allocated { get; private set; }

        /// <summary>Plays a pass, and says whether it drew a frame.</summary>
        public bool Pass()
        {
            const float blend = 0.5f;
            long before = GC.GetAllocatedBytesForCurrentThread();
            Frames.NoteInput();
            Allocated += GC.GetAllocatedBytesForCurrentThread() - before;
            Host.Tick();
            before = GC.GetAllocatedBytesForCurrentThread();
            bool draws = Frames.WantsFrame(Pixels, Focused, CatchingUp || Probes.CatchingUp, blend);
            Allocated += GC.GetAllocatedBytesForCurrentThread() - before;
            if (!draws)
            {
                return false;
            }

            Host.Draw(blend);
            before = GC.GetAllocatedBytesForCurrentThread();
            Frames.Drew(SettleSeconds);
            Allocated += GC.GetAllocatedBytesForCurrentThread() - before;
            Probes.Frame(Host.View, GraphicsSwitches.Off(Host.Graphics), Host.Time.Tick);
            return true;
        }

        /// <summary>Plays passes until one draws nothing, and says how many drew.</summary>
        public int PassesUntilRest()
        {
            int drew = 0;
            while (Pass())
            {
                drew++;
                Assert.True(drew < 1000, "The window never came to rest.");
            }

            return drew;
        }

        public void Dispose() => Host.Dispose();
    }

    /// <summary>
    /// Takes the reflection probes' pictures as a frame of the renderer does, with the schedule and the line it uses and
    /// no GPU: each probe that is due goes in line, and the one at the front is photographed.
    /// </summary>
    private sealed class Photographs
    {
        private readonly ReflectionProbeSchedule _schedule = new();
        private readonly ReflectionCaptureLine _line = new();
        private int _slots;

        /// <summary>The tick each probe was last photographed on, by the order they came.</summary>
        public Dictionary<int, long> TakenOn { get; } = [];

        public int Taken { get; private set; }

        public bool CatchingUp => _line.AnyNeeded;

        public void Frame(View view, RenderEffects off, long tick)
        {
            foreach (var request in ReflectionProbeUpdater.WantedReflectionProbes(view, off))
            {
                int slot = _schedule.SlotOf(request.Key);
                if (!_schedule.ShouldCapture(request, 0, slot >= 0 && _line.Holds(slot)))
                {
                    continue;
                }

                if (slot >= 0)
                {
                    _line.Ask(slot, request.ToProbe(), repeats: request.Update == ProbeUpdate.Always);
                }
                else
                {
                    slot = _slots++;
                    _line.Ask(slot, request.ToProbe());
                }

                _schedule.Asked(request, 0, slot);
            }

            if (_line.TakeNext(out int taken, out _))
            {
                TakenOn[taken] = tick;
                Taken++;
            }
        }
    }

    private static LiveWindow Resting()
    {
        var window = new LiveWindow();
        window.PassesUntilRest();
        return window;
    }

    private static Camera At(float x) => new(new Vector3(x, 0f, 0f), new Vector3(x, 0f, -1f));

    /// <summary>Everything that wakes the window by itself or by asking, and then lets it rest again.</summary>
    private static readonly Dictionary<string, Action<LiveWindow>> Reasons = new()
    {
        ["the game asks"] = window => window.Game.Display.Redraw(),
        ["a key"] = window => Tap(window, Key.Space),
        ["typed text"] = window => window.Host.Input.Keys.Typed('a'),
        ["the mouse moves"] = window => window.Host.Input.Mouse.Feed.MouseMoved(new Vector2(5f, 5f)),
        ["the wheel turns"] = window => window.Host.Input.Mouse.Feed.Scrolled(1f),
        ["the cursor leaves"] = window => window.Host.Input.Mouse.Feed.MouseLeftWindow(),
        ["a finger"] = window => window.Host.Input.Touches.Feed.Cancelled(1),
        ["the window's size"] = window => window.Pixels = (1000, 700),
        ["the window loses focus"] = window => window.Focused = false,
        ["the window's mode"] = window => window.Game.Display.Mode = WindowMode.BorderlessFullscreen,
        ["the window finds its picture damaged"] = window => window.Frames.Note(),
        ["a transition"] = window => window.Game.Transitions.Play(Transition.Fade(0.3f)),
        ["a cut"] = window => window.Game.Transitions.MarkCut(),
        ["a cutscene"] = window => window.Game.Director.Play(new Cutscene().Then(Shot.Hold(0.3f, At(1f)))),
        ["the split screen opens at once"] = window => window.Game.Split.Open(At(2f), seconds: 0f),
        ["a look"] = window => window.Game.Style.Use(Looks.Painterly, seconds: 0.3f),
        ["content saved"] = window => Assert.True(window.Game.Content.Data.Reload(TextWriter.Null)),
        ["a debug shape"] = window => window.Game.Debug.For(0.2f).Line(Vector3.Zero, Vector3.One, Color.White),
        ["a scene"] = window => window.Game.Scenes.Go(_ => { }),
    };

    public static TheoryData<string> ReasonNames => [.. Reasons.Keys];

    private static void Tap(LiveWindow window, Key key)
    {
        window.Host.Input.KeyDown(key);
        window.Host.Input.KeyUp(key);
    }

    [Theory]
    [MemberData(nameof(ReasonNames))]
    public void A_resting_window_draws_until_the_picture_settles_for(string reason)
    {
        using var window = Resting();

        Reasons[reason](window);

        // At least the two ticks the blend takes and the 48 frames of anti-aliasing. A scene swaps at the end of the tick
        // that asked, so its first frame may be the next one's.
        Assert.InRange(window.PassesUntilRest(), 50, 70);
        Assert.False(window.Pass());
    }

    [Fact]
    public void With_the_setting_off_every_pass_draws()
    {
        using var window = new LiveWindow(onDemand: false);

        for (int i = 0; i < 200; i++)
        {
            Assert.True(window.Pass());
        }

        Assert.Equal(200, window.Game.Draws);
    }

    [Fact]
    public void The_first_frames_are_drawn_without_a_reason_and_then_the_window_rests()
    {
        using var window = new LiveWindow();

        Assert.InRange(window.PassesUntilRest(), 48, 52);
        Assert.False(window.Pass());
    }

    [Fact]
    public void Turning_the_setting_on_settles_the_picture_first()
    {
        using var window = Resting();
        window.Host.Graphics.Screen.DrawOnDemand = false;
        Assert.True(window.Pass());

        window.Host.Graphics.Screen.DrawOnDemand = true;

        Assert.InRange(window.PassesUntilRest(), 48, 52);
    }

    [Fact]
    public void While_resting_the_game_ticks_and_its_Draw_is_not_called()
    {
        using var window = Resting();
        int updates = window.Game.Updates;
        int draws = window.Game.Draws;

        for (int i = 0; i < 100; i++)
        {
            Assert.False(window.Pass());
        }

        Assert.Equal(updates + 100, window.Game.Updates);
        Assert.Equal(draws, window.Game.Draws);
    }

    /// <summary>
    /// A window at rest with something in every place a pass looks: a picture and a button in the interface, a gamepad,
    /// an entity that sounds, an ambience and a hidden inner game.
    /// </summary>
    private static LiveWindow Furnished(TimeProvider? time = null)
    {
        var files = new MemoryContent()
            .Add("wind.wav", SoundTests.Wav(1))
            .Add("wind.ambience.json", "{ \"layers\": [ { \"file\": \"wind.wav\" } ] }"u8.ToArray());
        var window = new LiveWindow(files: files, time: time ?? new FakeTimeProvider());

        // As in live play from source, where the lines that say what bakes and what was reloaded have their places over
        // the game's interface.
        window.Host.DrawSteps.Interface.ShowsBakes = true;
        window.Host.DrawSteps.Interface.Reloads.Watch(CodeReloads.DotnetWatch, restarted: false);
        window.Host.DrawSteps.Interface.Reloads.Saves.Ready = true;
        var content = window.Game.Content;
        window.Game.Kept = new VStack { new Text("Still"), new Button("Press", () => { }), new Image(content.UiImages.Image(2, 2, new byte[16])) };
        window.Game.World.Spawn(Transform.At(Vector3.One), new Sound(content.Sounds.AddClip(SoundClip.Made("hum", 48_000, new float[480]))));
        window.Game.World.Spawn(new Ambience(content.Sounds.Ambience("wind.ambience.json")));
        window.Game.Inner.Start<Empty>(new InnerGameOptions(64, 64)).Hidden = true;

        // The first poll plugs the gamepad in, and the second finds nothing new.
        Poll(window, 0f, 0f, -1f);
        window.Pass();
        Poll(window, 0f, 0f, -1f);
        window.PassesUntilRest();
        return window;
    }

    [Fact]
    public void A_resting_pass_allocates_nothing()
    {
        using var window = Furnished();

        // Warm up first, so lists have grown and lazy setup is done.
        for (int i = 0; i < 100; i++)
        {
            Assert.False(window.Pass());
        }

        long before = window.Allocated;
        for (int i = 0; i < 200; i++)
        {
            Assert.False(window.Pass());
        }

        Assert.Equal(0, window.Allocated - before);
    }

    [Fact]
    public void A_resting_window_draws_a_frame_when_the_reload_line_changes()
    {
        var time = new FakeTimeProvider();
        using var window = Furnished(time);
        Assert.Contains("Up to date · started just now", window.Host.Ui.ShownText.Select(text => text.Text));

        time.Advance(TimeSpan.FromSeconds(9));
        Assert.False(window.Pass());

        time.Advance(TimeSpan.FromSeconds(1));
        Assert.True(window.Pass());
        Assert.Contains("Up to date · started 10 s ago", window.Host.Ui.ShownText.Select(text => text.Text));
    }

    [Fact]
    public void Deciding_on_a_frame_allocates_nothing_while_a_look_eases_in()
    {
        using var window = Furnished();

        // Without a name of its own, only what the look shows tells it from the one before.
        window.Game.Style.Use(Looks.Painterly with { Name = null }, seconds: 1000f);
        for (int i = 0; i < 100; i++)
        {
            Assert.True(window.Pass());
        }

        long before = window.Allocated;
        for (int i = 0; i < 200; i++)
        {
            Assert.True(window.Pass());
        }

        Assert.Equal(0, window.Allocated - before);
    }

    [Fact]
    public void Asking_on_every_tick_draws_every_pass()
    {
        using var window = Resting();

        for (int i = 0; i < 100; i++)
        {
            window.Game.Display.Redraw();
            Assert.True(window.Pass());
        }
    }

    [Fact]
    public void A_held_key_keeps_the_window_drawing_until_it_is_let_go()
    {
        using var window = Resting();
        window.Host.Input.KeyDown(Key.W);

        for (int i = 0; i < 100; i++)
        {
            Assert.True(window.Pass());
        }

        window.Host.Input.KeyUp(Key.W);
        Assert.InRange(window.PassesUntilRest(), 50, 52);
    }

    [Fact]
    public void A_held_mouse_button_keeps_the_window_drawing()
    {
        using var window = Resting();
        window.Host.Input.Mouse.Feed.MouseMoved(new Vector2(5f, 5f));
        window.Host.Input.Mouse.Feed.MouseButtonDown(MouseButton.Right);

        for (int i = 0; i < 100; i++)
        {
            Assert.True(window.Pass());
        }

        window.Host.Input.Mouse.Feed.MouseButtonUp(MouseButton.Right);
        Assert.InRange(window.PassesUntilRest(), 50, 52);
    }

    [Fact]
    public void A_finger_held_down_keeps_the_window_drawing()
    {
        using var window = Resting();
        window.Host.Input.Touches.Feed.Down(1, new Vector2(5f, 5f));

        for (int i = 0; i < 100; i++)
        {
            Assert.True(window.Pass());
        }

        window.Host.Input.Touches.Feed.Up(1);
        Assert.InRange(window.PassesUntilRest(), 50, 52);
    }

    /// <summary>A window at rest with a gamepad plugged in that nobody touches.</summary>
    private static LiveWindow RestingWithGamepad()
    {
        var window = Resting();
        Poll(window, 0f, 0f, -1f);
        Assert.True(window.Pass());
        Poll(window, 0f, 0f, -1f);
        window.PassesUntilRest();
        return window;
    }

    private static void Poll(LiveWindow window, float left, float right, float trigger, bool south = false)
    {
        var buttons = new bool[Input.GamepadButtonCount];
        buttons[(int)GamepadButton.South] = south;
        window.Host.Input.Gamepad.Polled(true, [left, 0f, 0f, right, -1f, trigger], buttons);
    }

    [Theory]
    [InlineData(0.5f, 0f, -1f, false)]
    [InlineData(0f, -0.5f, -1f, false)]
    [InlineData(0f, 0f, -0.8f, false)]
    [InlineData(0f, 0f, -1f, true)]
    public void A_gamepad_that_is_used_wakes_the_window(float left, float right, float trigger, bool south)
    {
        using var window = RestingWithGamepad();

        Poll(window, left, right, trigger, south);

        Assert.True(window.Pass());
    }

    [Fact]
    public void A_gamepad_that_trembles_at_rest_does_not_wake_the_window()
    {
        using var window = RestingWithGamepad();

        for (int i = 0; i < 10; i++)
        {
            Poll(window, 0.05f, -0.05f, i % 2 == 0 ? -0.99f : -1f);
            Assert.False(window.Pass());
        }
    }

    [Fact]
    public void A_trigger_pulled_slowly_wakes_the_window()
    {
        using var window = RestingWithGamepad();

        // A hundredth a poll is within the tremble, and three of them aren't.
        Poll(window, 0f, 0f, -0.99f);
        Assert.False(window.Pass());
        Poll(window, 0f, 0f, -0.98f);
        window.Pass();
        Poll(window, 0f, 0f, -0.97f);
        Assert.True(window.Pass());
    }

    [Fact]
    public void A_scripted_player_keeps_the_window_drawing()
    {
        using var window = Resting();

        window.Host.Script = new InputScript();

        for (int i = 0; i < 100; i++)
        {
            Assert.True(window.Pass());
        }
    }

    [Fact]
    public void The_stats_panel_keeps_the_window_drawing_and_leaves_with_a_frame()
    {
        using var window = Resting();
        window.Host.Stats.Shown = true;
        for (int i = 0; i < 100; i++)
        {
            Assert.True(window.Pass());
        }

        Assert.Contains(window.Host.Ui.ShownText, shown => shown.Text.Contains("fps"));
        window.Host.Stats.Shown = false;
        window.PassesUntilRest();

        Assert.DoesNotContain(window.Host.Ui.ShownText, shown => shown.Text.Contains("fps"));
    }

    [Fact]
    public void A_screenshot_from_code_gets_a_frame()
    {
        using var window = Resting();

        window.Game.Capture.Screenshot("never-written.png");

        Assert.True(window.Pass());
    }

    [Fact]
    public void A_recording_gets_every_frame()
    {
        using var window = Resting();
        window.Game.Capture.StartRecording("never-written.mp4");

        for (int i = 0; i < 100; i++)
        {
            Assert.True(window.Pass());
        }

        window.Game.Capture.StopRecording();
        window.PassesUntilRest();
    }

    [Fact]
    public void Content_brings_frames_until_it_has_loaded()
    {
        using var window = Resting();
        var loading = window.Game.Content.Store.Loading;
        loading.Streaming = true;

        loading.Added(1);
        for (int i = 0; i < 100; i++)
        {
            Assert.True(window.Pass());
        }

        loading.ItemLoaded(1);

        // The last pass that found it loading left 49 of its 50 frames.
        Assert.Equal(49, window.PassesUntilRest());
    }

    [Fact]
    public void Something_unloaded_gets_the_frame_that_frees_it()
    {
        using var window = Resting();
        var slots = window.Game.Content.Store.Slots;
        var image = window.Game.Content.UiImages.Image(2, 2, new byte[16]);
        slots.Seen = 1;
        window.PassesUntilRest();

        window.Game.Content.UiImages.Unload(image);

        Assert.True(window.Pass());
        slots.ReleasePendingUnloads();
        window.PassesUntilRest();
    }

    [Fact]
    public void A_cutscene_is_drawn_to_its_end()
    {
        using var window = Resting();
        window.Game.Director.Play(new Cutscene().Then(Shot.Move(3f, At(0f), At(3f))));

        // Three seconds are 90 ticks, and 50 frames follow the last.
        Assert.InRange(window.PassesUntilRest(), 90 + 48, 90 + 54);
    }

    [Fact]
    public void The_renderer_gets_frames_until_it_has_caught_up()
    {
        using var window = Resting();
        window.CatchingUp = true;
        for (int i = 0; i < 100; i++)
        {
            Assert.True(window.Pass());
        }

        window.CatchingUp = false;

        Assert.Equal(49, window.PassesUntilRest());
    }

    private static void Place(LiveWindow window, int probes, ProbeUpdate update)
    {
        for (int i = 0; i < probes; i++)
        {
            window.Game.World.Spawn(Transform.At(new Vector3(i, 0f, 0f)), new ReflectionCapture(new Vector3(-1f), new Vector3(1f), Update: update));
        }

        window.Game.Display.Redraw();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(64)] // the most a frame holds, more than the 48 frames of anti-aliasing
    public void A_window_with_probes_that_always_update_rests_once_each_shows_the_scene_as_it_stands(int probes)
    {
        using var window = Resting();
        Place(window, probes, ProbeUpdate.Always);

        // Each probe's first picture is worth waiting for, a frame for each. Then a tick for the blend, a round of them
        // all and the 48 frames of anti-aliasing.
        Assert.Equal(probes + 1 + probes + 48, window.PassesUntilRest());
        Assert.Equal(probes, window.Probes.TakenOn.Count);

        int taken = window.Probes.Taken;
        for (int i = 0; i < 100; i++)
        {
            window.Game.Display.Redraw();
            Assert.True(window.Pass());
        }

        // While frames come anyway, one is photographed in each.
        Assert.Equal(taken + 100, window.Probes.Taken);
        long last = window.Host.Time.Tick;
        Assert.Equal(1 + probes + 48, window.PassesUntilRest());

        // The blend shows what the last tick changed whole from two ticks on.
        Assert.All(window.Probes.TakenOn, probe => Assert.True(probe.Value >= last + 2, $"Probe {probe.Key} was photographed on tick {probe.Value}, and the scene stood still from {last + 2}."));
        for (int i = 0; i < 100; i++)
        {
            Assert.False(window.Pass());
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void A_window_with_probes_that_update_on_change_rests_once_each_has_its_picture(int probes)
    {
        using var window = Resting();
        Place(window, probes, ProbeUpdate.OnChange);

        Assert.Equal(probes + 1 + 48, window.PassesUntilRest());
        Assert.Equal(probes, window.Probes.Taken);
    }

    [Fact]
    public void With_reflections_off_probes_that_always_update_bring_no_frames()
    {
        using var window = Resting();
        window.Host.Graphics.Lighting.Reflections = false;

        Place(window, 5, ProbeUpdate.Always);

        Assert.Equal(2 + 48, window.PassesUntilRest());
        Assert.Equal(0, window.Probes.Taken);
    }

    [Fact]
    public void A_picture_that_settles_by_the_clock_is_drawn_for_that_long()
    {
        using var window = Resting();
        window.SettleSeconds = 4f;

        window.Game.Display.Redraw();

        // Four seconds at 30 ticks a second, then the 48 frames of anti-aliasing.
        Assert.Equal(120 + 48, window.PassesUntilRest());
    }

    [Fact]
    public void An_inner_game_keeps_the_window_drawing_until_it_is_hidden()
    {
        using var window = Resting();
        var inner = window.Game.Inner.Start<Empty>(new InnerGameOptions(64, 64));
        for (int i = 0; i < 100; i++)
        {
            Assert.True(window.Pass());
        }

        inner.Hidden = true;

        Assert.Equal(49, window.PassesUntilRest());
    }

    [Fact]
    public void A_value_easing_in_the_view_is_drawn_to_its_end()
    {
        using var window = Resting();
        window.Game.Lid = 1f;
        window.Game.Display.Redraw();

        // Half a second is 15 ticks, and the last of them starts a tail of 50 frames.
        Assert.InRange(window.PassesUntilRest(), 15 + 49, 15 + 51);
    }

    [Fact]
    public void A_state_the_interface_shows_brings_two_frames_when_it_changes()
    {
        using var window = Resting();

        window.Game.Label = "Changed";

        Assert.Equal(2, window.PassesUntilRest());
        Assert.Contains(window.Host.Ui.ShownText, shown => shown.Text == "Changed");
    }

    [Fact]
    public void An_interface_that_moves_is_drawn_until_it_stands_still()
    {
        using var window = Resting();
        window.Game.Over = new Slider();
        window.PassesUntilRest();

        // The pass that starts the slide still shows it where it was, so it has nothing to draw.
        window.Game.Over = new Slider(100f);
        Assert.False(window.Pass());

        // The slide takes a second, 30 ticks, and the last change brings one more frame.
        Assert.Equal(31, window.PassesUntilRest());
        Assert.False(window.Pass());
    }

    /// <summary>Slides a text to the right over a second.</summary>
    private sealed record Slider(float To = 0f) : UiView
    {
        public override UiView Body => new Text("o").Offset(UseAnimation(To, 1f, Easing.Linear), 0f);
    }

    [Fact]
    public void A_tooltip_that_comes_after_the_window_has_come_to_rest_is_in_the_very_next_frame()
    {
        using var window = Resting();
        window.Game.Over = new Text("Help").Tooltip(new Text("tip"), 3f);
        window.PassesUntilRest();
        var help = window.Host.Ui.ShownText.Single(shown => shown.Text == "Help").Frame;
        window.Host.Input.Mouse.Feed.MouseMoved(new Vector2(help.X + help.Width / 2f, help.Y + help.Height / 2f));

        // The mouse is good for 50 frames or so, and the tooltip comes after 90 ticks.
        Assert.InRange(window.PassesUntilRest(), 50, 60);
        int passes = 0;
        while (!window.Pass() && passes < 100)
        {
            Assert.DoesNotContain(window.Host.Ui.ShownText, shown => shown.Text == "tip");
            passes++;
        }

        Assert.InRange(passes, 20, 45);
        Assert.Contains(window.Host.Ui.ShownText, shown => shown.Text == "tip");
    }

    [Fact]
    public void A_toast_goes_away_by_itself_while_the_window_rests()
    {
        using var window = Resting();
        var toasts = new Toasts();
        window.Game.Over = new Text("under").Toasts(toasts);
        window.PassesUntilRest();
        toasts.Show("Saved", seconds: 2f);

        int passes = 0;
        while (passes < 40)
        {
            window.Pass();
            passes++;
        }

        Assert.False(window.Pass());
        Assert.Contains(window.Host.Ui.ShownText, shown => shown.Text == "Saved");
        int draws = window.Game.Draws;
        while (passes < 100)
        {
            window.Pass();
            passes++;
        }

        Assert.True(window.Game.Draws > draws, "No frame was drawn as the toast left.");
        Assert.DoesNotContain(window.Host.Ui.ShownText, shown => shown.Text == "Saved");
        Assert.False(window.Pass());
    }

    [Fact]
    public void A_sound_played_while_resting_is_handed_to_the_mixer()
    {
        using var window = Resting();
        var clip = window.Game.Content.Sounds.AddClip(SoundClip.Made("beep", 48_000, new float[480]));
        Heard(window);

        window.Game.Once = () => window.Host.Audio.Play(clip);

        Assert.False(window.Pass());
        Assert.Contains(AudioCommandKind.StartVoice, Heard(window));
    }

    [Fact]
    public void An_entity_that_sounds_is_heard_and_goes_quiet_while_resting()
    {
        using var window = Resting();
        var clip = window.Game.Content.Sounds.AddClip(SoundClip.Made("hum", 48_000, new float[480]));
        Heard(window);

        var entity = window.Game.World.Spawn(new Sound(clip));
        Assert.False(window.Pass());
        Assert.Contains(AudioCommandKind.StartVoice, Heard(window));

        window.Game.World.Destroy(entity);
        Assert.False(window.Pass());
        Assert.Contains(AudioCommandKind.StopVoice, Heard(window));
    }

    [Fact]
    public void An_ambience_starts_while_resting()
    {
        var files = new MemoryContent()
            .Add("wind.wav", SoundTests.Wav(1))
            .Add("wind.ambience.json", "{ \"layers\": [ { \"file\": \"wind.wav\" } ] }"u8.ToArray());
        using var window = new LiveWindow(files: files);
        var wind = window.Game.Content.Sounds.Ambience("wind.ambience.json");
        window.PassesUntilRest();
        Heard(window);

        window.Game.World.Spawn(new Ambience(wind));

        Assert.False(window.Pass());
        Assert.Contains(AudioCommandKind.StartAmbience, Heard(window));
    }

    // What the mixer would take now. Only what was handed over can be taken.
    private static List<AudioCommandKind> Heard(LiveWindow window)
    {
        var kinds = new List<AudioCommandKind>();
        while (window.Host.Audio.Commands.TryPop(out var command))
        {
            kinds.Add(command.Kind);
        }

        return kinds;
    }

    [Fact]
    public void An_interface_that_breaks_while_resting_shows_the_error_in_a_frame()
    {
        using var errors = new StringWriter();
        using var window = new LiveWindow(errors: errors);
        window.PassesUntilRest();

        window.Game.BreakUi = true;

        Assert.True(window.Pass());
        Assert.Contains("Ui broke", errors.ToString());
        Assert.Contains(window.Host.Ui.ShownText, shown => shown.Text.Contains("Ui broke"));
    }

    [Fact]
    public void An_interface_that_breaks_while_resting_closes_a_game_without_hot_reload()
    {
        using var window = Resting();

        window.Game.BreakUi = true;

        var error = Assert.Throws<InvalidOperationException>(() => window.Pass());
        Assert.Equal("Ui broke", error.Message);
    }

    [Fact]
    public void Asking_for_a_frame_does_nothing_in_a_headless_run()
    {
        using var run = HeadlessGame.Create<Still>(1);

        run.Game.Display.Redraw();
        run.Ticks(2);

        Assert.Equal(2, run.Game.Updates);
    }
}
