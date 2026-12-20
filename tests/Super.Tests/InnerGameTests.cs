using System.Numerics;
using Microsoft.Extensions.DependencyInjection;
using Super.Testing;
using Super.Ui;

namespace Super.Tests;

public class InnerGameTests
{
    /// <summary>What the outer game hands the inner one, when it registers it.</summary>
    private sealed record Note(string Text);

    /// <summary>The inner game: counts its ticks, frames and presses of Space, and shows a button.</summary>
    private sealed class Counter(Input input, IServiceProvider services) : IGame
    {
        public int Updates { get; private set; }

        public int Draws { get; private set; }

        public int Presses { get; private set; }

        public int Clicks { get; private set; }

        public Vector2 Screen { get; private set; }

        public string? Note => services.GetService<Note>()?.Text;

        public UiView Ui => new Button("Count", () => Clicks++).Id("count");

        public void Update(GameTime time)
        {
            Updates++;
            Screen = input.ScreenSize;
            if (input.Pressed(Key.Space))
            {
                Presses++;
            }
        }

        public void Draw(View view)
        {
            Draws++;
            view.Model(1, ModelRef.Cube, Matrix4x4.Identity);
        }
    }

    /// <summary>The outer game: starts a counter while loading, and counts its own presses of Space.</summary>
    private sealed class Outer(InnerGames inner, Input input) : IGame
    {
        public static Action<IServiceCollection>? Services { get; set; }

        public InnerGames Inner => inner;

        public InnerGame<Counter> Shown { get; private set; } = null!;

        public int Presses { get; private set; }

        public void Load() => Shown = inner.Start<Counter>(new InnerGameOptions(320, 180), Services);

        public void Update(GameTime time)
        {
            if (input.Pressed(Key.Space))
            {
                Presses++;
            }
        }
    }

    private static HeadlessRun<Outer> Start(Action<IServiceCollection>? services = null)
    {
        Outer.Services = services;
        return HeadlessGame.Create<Outer>(1);
    }

    [Fact]
    public void An_inner_game_plays_a_tick_for_each_of_the_outer_games()
    {
        using var run = Start();

        run.Ticks(7);

        Assert.Equal(7, run.Game.Shown.Game.Updates);
        Assert.Equal(7, run.Game.Shown.Time.Tick);
    }

    [Fact]
    public void A_paused_inner_game_plays_no_ticks_until_it_goes_on()
    {
        using var run = Start();
        run.Ticks(3);

        run.Game.Shown.Paused = true;
        run.Ticks(5);
        int paused = run.Game.Shown.Game.Updates;
        run.Game.Shown.Paused = false;
        run.Ticks(2);

        Assert.Equal(3, paused);
        Assert.Equal(5, run.Game.Shown.Game.Updates);
    }

    [Fact]
    public void An_inner_game_is_drawn_with_each_frame_of_the_outer_game()
    {
        using var run = Start();
        run.Ticks(1);
        int before = run.Game.Shown.Game.Draws;

        run.Frame(0.5f);
        run.Frame(0.5f);

        Assert.Equal(2, run.Game.Shown.Game.Draws - before);
    }

    [Fact]
    public void A_hidden_inner_game_isnt_drawn_but_plays_on()
    {
        using var run = Start();
        run.Game.Shown.Hidden = true;
        int before = run.Game.Shown.Game.Draws;

        run.Ticks(4);
        run.Frame(0.5f);

        Assert.Equal(before, run.Game.Shown.Game.Draws);
        Assert.Equal(4, run.Game.Shown.Game.Updates);
    }

    [Fact]
    public void An_inner_games_screen_is_its_picture()
    {
        using var run = Start();

        run.Ticks(1);

        Assert.Equal(new Vector2(320f, 180f), run.Game.Shown.Game.Screen);
        Assert.Equal(320, run.Game.Shown.Image.Width);
        Assert.Equal(180, run.Game.Shown.Image.Height);
    }

    [Fact]
    public void A_script_plays_into_the_inner_game_and_not_the_outer_one()
    {
        using var run = Start();
        run.Game.Shown.Script = new InputScript().Wait(2).Press(Key.Space);

        run.Ticks(6);

        Assert.Equal(1, run.Game.Shown.Game.Presses);
        Assert.Equal(0, run.Game.Presses);
    }

    [Fact]
    public void The_outer_games_input_doesnt_reach_the_inner_game()
    {
        using var run = Start();
        run.Play(new InputScript().Wait(2).Press(Key.Space));

        run.Ticks(6);

        Assert.Equal(1, run.Game.Presses);
        Assert.Equal(0, run.Game.Shown.Game.Presses);
    }

    [Fact]
    public void A_script_clicks_a_button_of_the_inner_games_interface()
    {
        using var run = Start();
        run.Ticks(1);
        run.Frame(1f);
        run.Game.Shown.Script = new InputScript().Click("count");

        for (int tick = 0; tick < 6; tick++)
        {
            run.Ticks(1);
            run.Frame(1f);
        }

        Assert.Equal(1, run.Game.Shown.Game.Clicks);
    }

    [Fact]
    public void An_inner_game_gets_what_the_outer_game_registers_for_it()
    {
        using var run = Start(services => services.AddSingleton(new Note("from outside")));

        Assert.Equal("from outside", run.Game.Shown.Game.Note);
    }

    [Fact]
    public void Entering_and_left_wrap_each_tick_and_each_frame_of_the_inner_game()
    {
        using var run = Start();
        var shown = run.Game.Shown;
        var seen = new List<string>();
        int before = shown.Game.Draws;
        shown.Entering += () => seen.Add($"in {shown.Game.Updates} {shown.Game.Draws - before}");
        shown.Left += () => seen.Add($"out {shown.Game.Updates} {shown.Game.Draws - before}");

        run.Ticks(1);

        Assert.Equal(["in 0 0", "out 1 0", "in 1 0", "out 1 1"], seen);
    }

    [Fact]
    public void An_ended_inner_game_plays_and_draws_no_more()
    {
        using var run = Start();
        run.Ticks(2);
        var shown = run.Game.Shown;
        int before = shown.Game.Draws;

        shown.Dispose();
        run.Ticks(3);
        run.Frame(0.5f);

        Assert.Equal(2, shown.Game.Updates);
        Assert.Equal(before, shown.Game.Draws);
        Assert.Empty(run.Game.Inner.Running);
    }

    [Fact]
    public void Ending_an_inner_game_twice_does_nothing_more()
    {
        using var run = Start();
        var shown = run.Game.Shown;

        shown.Dispose();
        shown.Dispose();

        Assert.Empty(run.Game.Inner.Running);
    }

    [Theory]
    [InlineData(0, 64)]
    [InlineData(64, -1)]
    public void An_inner_game_with_no_pixels_is_refused(int width, int height)
    {
        using var run = Start();

        Assert.Throws<ArgumentOutOfRangeException>(() => run.Game.Inner.Start<Counter>(new InnerGameOptions(width, height)));
    }
}
