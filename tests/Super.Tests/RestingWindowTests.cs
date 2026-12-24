using System.Numerics;
using Rendition;
using Silk.NET.GLFW;
using Super.Ui;

namespace Super.Tests;

/// <summary>
/// The loop of live play, <see cref="WindowPlay"/>, in a window that is never shown, while
/// <see cref="GraphicsScreen.DrawOnDemand"/> is on. What brings a frame is checked in <see cref="FramesOnDemandTests"/>,
/// which plays the passes itself; this checks that the real loop hands over all that decides it, on a real GPU.
/// </summary>
[Collection(Name)]
[Trait("Needs", "GPU")]
[Trait("Speed", "Slow")]
public class RestingWindowTests
{
    public const string Name = "Resting window";

    /// <summary>How many ticks in a row without a frame count as resting: half a second.</summary>
    private const int RestTicks = 30;

    /// <summary>The tick to give up on, for a window that doesn't come to rest: ten seconds in.</summary>
    private const long LastTick = 600;

    /// <summary>A point where the window had come to rest: the frames drawn by then, and the tick after the last of them.</summary>
    private readonly record struct Rest(int Draws, long Tick);

    /// <summary>Does the next of its steps each time the window has come to rest, and quits at the rest after the last one.</summary>
    private sealed class Dozing(GameDisplay display, World world) : IGame
    {
        private int _drawsLastTick;
        private int _still;

        public GameDisplay Display => display;

        public World World => world;

        public Queue<Action> Steps { get; } = [];

        /// <summary>Runs on every tick, before anything else.</summary>
        public Action? EachTick { get; set; }

        /// <summary>The finish each frame asks for.</summary>
        public PostSettings Finish { get; set; }

        public List<Rest> Rests { get; } = [];

        public int Draws { get; private set; }

        public string Label { get; set; } = "Awake";

        public UiView Ui => new Text(Label);

        public void Update(GameTime time)
        {
            EachTick?.Invoke();
            _still = Draws == _drawsLastTick ? _still + 1 : 0;
            _drawsLastTick = Draws;
            if (_still == RestTicks)
            {
                _still = 0;
                Rests.Add(new Rest(Draws, time.Tick - RestTicks));
                if (Steps.TryDequeue(out var step))
                {
                    step();
                }
                else
                {
                    display.Quit();
                }
            }

            if (time.Tick >= LastTick)
            {
                display.Quit();
            }
        }

        public void Draw(View view)
        {
            Draws++;
            view.Effects.Finish(Finish);
        }
    }

    /// <summary>A game, a hidden window, and what the live loop draws it with, for a test to reach into as it plays.</summary>
    private sealed class LiveLoop : IDisposable
    {
        public LiveLoop(bool onDemand = true)
        {
            // Without light probes, which take hundreds of frames to fill in and keep the window from resting meanwhile.
            Host = new GameHost<Dozing>(1, 60, null, graphics: new Graphics
            {
                Screen = { DrawOnDemand = onDemand, MaxFramesPerSecond = 120 },
                Lighting = { LightProbes = false },
            });

            // Something to see, as an empty scene is drawn without most effects, reflection probes among them.
            Game.World.Spawn(new Camera(new Vector3(0f, 1.5f, 3.5f), Vector3.Zero));
            Game.World.Spawn(Transform.At(Vector3.Zero), new Model(ModelRef.Cube, Vector3.One));
            Window = new OsWindow(new WindowSetup("Resting window test", 160, 90) { Hidden = true });
            Scene = new SceneRenderer(new RendererOptions
            {
                Surface = RendererSurface.Window(Window.Handle),
                Width = 160,
                Height = 90,
                DisableRayTracing = true,
            });
        }

        public GameHost<Dozing> Host { get; }

        public OsWindow Window { get; }

        public SceneRenderer Scene { get; }

        public Dozing Game => Host.Game;

        /// <summary>Plays until the game quits, and gives each point where the window rested.</summary>
        public List<Rest> Play()
        {
            var frames = new WindowFrames(Window.FramebufferSize, Scene, hidden: true);
            new WindowPlay(Window, Scene, frames, new WindowCursor(), hidden: true, Task.CompletedTask).Run(Host, Game.Display);
            return Game.Rests;
        }

        /// <summary>Plays until the window rests, does <paramref name="step"/>, and says how many frames that brought.</summary>
        public int FramesAfter(Action step)
        {
            Game.Steps.Enqueue(step);
            var rests = Play();
            Assert.Equal(2, rests.Count);
            return rests[1].Draws - rests[0].Draws;
        }

        public void Dispose()
        {
            Scene.Dispose();
            Window.Dispose();
            Host.Dispose();
        }
    }

    /// <summary>Only the main thread makes windows on a Mac.</summary>
    private static bool CannotMakeWindows => OperatingSystem.IsMacOS();

    [Fact]
    public void The_live_loop_draws_its_first_frames_rests_and_wakes_for_the_interface_and_the_game()
    {
        if (CannotMakeWindows)
        {
            return;
        }

        using var loop = new LiveLoop();
        loop.Game.Steps.Enqueue(() => loop.Game.Label = "Changed");
        loop.Game.Steps.Enqueue(loop.Game.Display.Redraw);

        var rests = loop.Play();

        Assert.Equal(3, rests.Count);
        Assert.InRange(rests[0].Draws, FrameDemand.SettleFrames, 200);
        Assert.Equal(2, rests[1].Draws - rests[0].Draws);
        Assert.InRange(rests[2].Draws - rests[1].Draws, FrameDemand.SettleFrames, 80);
    }

    [Fact]
    public void With_the_setting_off_the_live_loop_never_rests()
    {
        if (CannotMakeWindows)
        {
            return;
        }

        using var loop = new LiveLoop(onDemand: false);

        Assert.Empty(loop.Play());
        Assert.True(loop.Game.Draws > 100, $"Only {loop.Game.Draws} frames were drawn in ten seconds.");
    }

    [Fact]
    public void A_key_held_down_brings_frames_to_the_live_loop()
    {
        if (CannotMakeWindows)
        {
            return;
        }

        using var loop = new LiveLoop();
        var input = loop.Host.Input;

        // Held until a frame has come, as a pass may play two ticks and the second would use up a tap.
        int? drawsWhenPressed = null;
        loop.Game.EachTick = () =>
        {
            if (loop.Game.Draws > drawsWhenPressed)
            {
                drawsWhenPressed = null;
                input.KeyUp(Key.Space);
            }
        };

        int frames = loop.FramesAfter(() =>
        {
            drawsWhenPressed = loop.Game.Draws;
            input.KeyDown(Key.Space);
        });

        Assert.InRange(frames, FrameDemand.SettleFrames, 100);
    }

    [Fact]
    public void A_damaged_window_is_drawn_again_by_the_live_loop()
    {
        if (CannotMakeWindows)
        {
            return;
        }

        using var loop = new LiveLoop();

        int frames = loop.FramesAfter(() => Damaged(loop.Window));

        Assert.InRange(frames, FrameDemand.SettleFrames, 100);
    }

    /// <summary>
    /// Calls what the window calls when the system asks for its picture again, which it never does for a hidden one.
    /// GLFW gives the callback out only in exchange for another, so it's put back.
    /// </summary>
    private static unsafe void Damaged(OsWindow window)
    {
        GlfwCallbacks.WindowRefreshCallback? damaged = window.GlfwApi.SetWindowRefreshCallback(window.NativeWindow, null);
        Assert.NotNull(damaged);
        window.GlfwApi.SetWindowRefreshCallback(window.NativeWindow, damaged);
        damaged(window.NativeWindow);
    }

    [Fact]
    public void Ticks_the_live_loop_did_not_draw_without_focus_are_made_up_for_once_it_may()
    {
        if (CannotMakeWindows)
        {
            return;
        }

        using var loop = new LiveLoop();
        var screen = loop.Host.Graphics.Screen;
        int undrawn = 0;
        int missed = 0;
        loop.Game.EachTick = () =>
        {
            if (undrawn > 0 && --undrawn == 0)
            {
                missed = loop.Game.Draws;
                screen.UnfocusedMaxFramesPerSecond = -1;
            }
        };

        // A hidden window never has the keyboard, so this stops its frames.
        int frames = loop.FramesAfter(() =>
        {
            Assert.False(loop.Window.HasFocus);
            screen.UnfocusedMaxFramesPerSecond = 0;
            undrawn = 10;
        });

        Assert.Equal(loop.Game.Rests[0].Draws, missed);
        Assert.InRange(frames, FrameDemand.SettleFrames, 100);
    }

    [Fact]
    public void The_live_loop_draws_while_the_renderer_is_catching_up()
    {
        if (CannotMakeWindows)
        {
            return;
        }

        using var loop = new LiveLoop();

        // Straight to the renderer, so nothing but its own word says that a frame is due.
        int frames = loop.FramesAfter(() => loop.Scene.Renderer.Reflections.Add(
            new ReflectionProbe { Position = Vector3.Zero, BoxMin = new Vector3(-4f), BoxMax = new Vector3(4f) }));

        Assert.InRange(frames, FrameDemand.SettleFrames, 100);
        Assert.Equal(1, loop.Scene.Renderer.Reflections.CapturesDrawn);
    }

    [Fact]
    public void A_bake_saved_while_the_live_loop_rests_brings_the_frame_that_reads_it()
    {
        if (CannotMakeWindows)
        {
            return;
        }

        using var loop = new LiveLoop();
        var written = loop.Scene.Baking.Written;

        int frames = loop.FramesAfter(() => written.Written("lighting/room/00000000000000ab.lightbake"));

        Assert.InRange(frames, FrameDemand.SettleFrames, 100);
        Assert.False(written.Any);
    }

    [Fact]
    public void The_live_loop_draws_for_as_long_as_the_exposure_may_adapt()
    {
        if (CannotMakeWindows)
        {
            return;
        }

        using var loop = new LiveLoop();

        // Four stops at two a second are two seconds, or 120 ticks, both at the start and after the game asks.
        loop.Game.Finish = new PostSettings { AutoExposure = true, AdaptationSpeed = 2f, Metering = new MeteringSettings { DarkSpeed = 2f } };
        long asked = 0;
        loop.Game.Steps.Enqueue(() =>
        {
            asked = loop.Host.Time.Tick;
            loop.Game.Display.Redraw();
        });

        var rests = loop.Play();

        Assert.Equal(2, rests.Count);
        Assert.InRange(rests[1].Tick - asked, 120, 300);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void The_live_loop_rests_with_probes_that_always_update_after_a_picture_of_each(int probes)
    {
        if (CannotMakeWindows)
        {
            return;
        }

        using var loop = new LiveLoop();
        for (int i = 0; i < probes; i++)
        {
            loop.Game.World.Spawn(Transform.At(new Vector3(i, 0f, 0f)), new ReflectionCapture(new Vector3(-1f), new Vector3(1f), Update: ProbeUpdate.Always));
        }

        int before = 0;
        int frames = loop.FramesAfter(() =>
        {
            before = loop.Scene.Renderer.Reflections.CapturesDrawn;
            loop.Game.Display.Redraw();
        });

        // One is photographed in every frame, and there are frames for all of them and for anti-aliasing after that.
        Assert.InRange(frames, FrameDemand.SettleFrames + probes, 100);
        Assert.Equal(frames, loop.Scene.Renderer.Reflections.CapturesDrawn - before);
    }
}

[CollectionDefinition(RestingWindowTests.Name, DisableParallelization = true)]
public class RestingWindowCollection;
