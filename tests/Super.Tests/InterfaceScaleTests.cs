using System.Numerics;
using Super.Testing;
using Super.Ui;

namespace Super.Tests;

/// <summary>A game sets its interface scale through <see cref="GameDisplay"/>, at the start or while it runs.</summary>
public sealed class InterfaceScaleTests
{
    private sealed class Scaled(GameDisplay display) : IGame
    {
        public GameDisplay Display { get; } = display;

        public int Clicks { get; private set; }

        public void Update(GameTime time)
        {
        }

        public UiView Ui => new Button("Go", () => Clicks++).Frame(100f, 40f).Id("go")
            .Frame(maxWidth: UiExtensions.Infinity, maxHeight: UiExtensions.Infinity, alignment: Alignment.TopLeading)
            .Id("all");
    }

    private sealed class StartsAtThree : IGame
    {
        public StartsAtThree(GameDisplay display)
        {
            display.UiScale = 3f;
        }

        public void Update(GameTime time)
        {
        }
    }

    [Fact]
    public void A_scale_set_while_the_game_runs_lays_the_interface_out_again()
    {
        using var run = HeadlessGame.Create<Scaled>(seed: 1);
        run.Ticks(1);
        var whole = run.FrameOf("all");

        run.Game.Display.UiScale = 2f;
        run.Ticks(1);

        Assert.Equal(2f, run.UiScale);
        Assert.Equal(new UiRect(0f, 0f, whole.Width / 2f, whole.Height / 2f), run.FrameOf("all"));
        Assert.Equal(new UiSize(100f, 40f), run.FrameOf("go").Size);
    }

    [Fact]
    public void The_mouse_follows_a_scale_set_while_the_game_runs()
    {
        using var run = HeadlessGame.Create<Scaled>(seed: 1);
        run.Ticks(1);
        run.Game.Display.UiScale = 2f;
        run.Ticks(1);

        // The button's middle is 50 units in and 20 down, which is this pixel at a scale of 2.
        run.Input.Click(MouseButton.Left, new Vector2(100f, 40f));
        run.Ticks(3);

        Assert.Equal(1, run.Game.Clicks);
    }

    [Fact]
    public void The_game_reads_the_scale_a_test_or_the_command_line_set()
    {
        using var run = HeadlessGame.Create<Scaled>(seed: 1);

        run.UiScale = 1.5f;

        Assert.Equal(1.5f, run.Game.Display.UiScale);
    }

    [Fact]
    public void A_scale_set_in_the_constructor_is_the_one_the_game_starts_with()
    {
        using var host = new GameHost<StartsAtThree>(seed: 1, ticksPerSecond: 60, configure: null);

        Game.Prepare(host, GameArguments.Parse([]), new GameOptions { UiScale = 2f });

        Assert.Equal(3f, host.Ui.Scale);
    }

    [Fact]
    public void The_command_line_overrides_a_scale_set_in_the_constructor()
    {
        using var host = new GameHost<StartsAtThree>(seed: 1, ticksPerSecond: 60, configure: null);

        Game.Prepare(host, GameArguments.Parse(["--ui-scale", "1.5"]), new GameOptions());

        Assert.Equal(1.5f, host.Ui.Scale);
    }

    [Fact]
    public void Without_a_scale_from_the_game_the_options_give_it()
    {
        using var host = new GameHost<Scaled>(seed: 1, ticksPerSecond: 60, configure: null);

        Game.Prepare(host, GameArguments.Parse([]), new GameOptions { UiScale = 2f });

        Assert.Equal(2f, host.Game.Display.UiScale);
    }

    [Fact]
    public void On_a_screen_with_two_pixels_a_point_the_interface_is_drawn_twice_the_scale()
    {
        using var host = new GameHost<Scaled>(seed: 1, ticksPerSecond: 60, configure: null);
        var display = host.Game.Display;
        display.PixelsPerPoint = 2f;

        display.UiScale = 1.5f;

        Assert.Equal(3f, host.Ui.Scale);
        Assert.Equal(1.5f, display.UiScale);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(-1f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void A_scale_must_be_a_number_above_zero(float scale)
    {
        var display = new GameDisplay();

        Assert.Throws<ArgumentOutOfRangeException>(() => display.UiScale = scale);
        Assert.Equal(1f, display.UiScale);
    }
}
