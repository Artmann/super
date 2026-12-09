using System.Numerics;
using Super.Testing;
using Super.Ui;

namespace Super.Tests.Ui;

/// <summary>Hold buttons, which only act once they've been held long enough, by the mouse, a key or the gamepad.</summary>
public sealed class HoldTests
{
    // Half a second at 30 ticks a second.
    private const int Needed = 15;

    private static HeadlessRun<PointerGame> Run(Func<PointerGame, UiView> screen) => PointerGame.Show(screen);

    private static UiView Quit(Action quit, bool off = false) =>
        FocusTests.Corner(new HoldButton("Quit", quit, 0.5f) { Disabled = off }.Id("quit"));

    private static Vector2 Middle(HeadlessRun<PointerGame> run)
    {
        var frame = run.FrameOf("quit");
        return new Vector2(frame.X + frame.Width / 2f, frame.Y + frame.Height / 2f);
    }

    private static void PressMouse(HeadlessRun<PointerGame> run)
    {
        run.Input.MoveMouse(Middle(run));
        run.Ticks(1);
        run.Input.Hold(MouseButton.Left);
    }

    [Fact]
    public void Holding_the_mouse_on_it_acts_once_it_is_full_and_only_once()
    {
        int quits = 0;
        using var run = Run(_ => Quit(() => quits++));
        PressMouse(run);

        run.Ticks(Needed - 1);
        Assert.Equal(0, quits);
        Assert.Equal("0.933", run.Element("quit").Value);

        run.Ticks(2);
        Assert.Equal(1, quits);
        Assert.Equal("1", run.Element("quit").Value);

        run.Ticks(Needed * 2);
        Assert.Equal(1, quits);
    }

    [Fact]
    public void Letting_go_early_does_nothing_and_empties_it()
    {
        int quits = 0;
        using var run = Run(_ => Quit(() => quits++));
        PressMouse(run);
        run.Ticks(Needed / 2);
        run.Input.Release(MouseButton.Left);
        run.Ticks(Needed * 2);

        Assert.Equal(0, quits);
        Assert.Equal("0", run.Element("quit").Value);
    }

    [Fact]
    public void A_hold_starts_again_from_empty_after_letting_go()
    {
        int quits = 0;
        using var run = Run(_ => Quit(() => quits++));
        PressMouse(run);
        run.Ticks(Needed - 3);
        run.Input.Release(MouseButton.Left);
        run.Ticks(1);
        run.Input.Hold(MouseButton.Left);
        run.Ticks(Needed - 3);

        Assert.Equal(0, quits);
    }

    [Fact]
    public void Moving_off_it_while_held_stops_the_hold()
    {
        int quits = 0;
        using var run = Run(_ => Quit(() => quits++));
        PressMouse(run);
        run.Ticks(3);
        run.Input.MoveMouse(new Vector2(700f, 500f));
        run.Ticks(Needed * 2);

        Assert.Equal(0, quits);
        Assert.Equal("0", run.Element("quit").Value);
    }

    [Fact]
    public void Holding_Enter_on_it_acts_and_a_tap_does_not()
    {
        int quits = 0;
        using var run = Run(_ => Quit(() => quits++));
        PointerGame.Press(run, Key.Tab);
        PointerGame.Press(run, Key.Enter);
        run.Ticks(Needed * 2);
        Assert.Equal(0, quits);

        run.Input.Hold(Key.Enter);
        run.Ticks(Needed + 2);
        Assert.Equal(1, quits);
    }

    [Fact]
    public void Holding_South_on_it_acts()
    {
        int quits = 0;
        using var run = Run(_ => Quit(() => quits++));
        run.Input.ConnectGamepad("Xbox Controller");
        PointerGame.Press(run, Key.Tab);
        run.Input.Hold(GamepadButton.South);
        run.Ticks(Needed - 2);
        Assert.Equal(0, quits);

        run.Ticks(4);
        Assert.Equal(1, quits);
    }

    [Fact]
    public void Filling_it_plays_the_confirm_sound()
    {
        using var run = Run(_ => Quit(() => { }));
        PressMouse(run);
        run.Ticks(Needed - 2);
        Assert.DoesNotContain(run.Sounds, sound => sound.Clip == "interface/confirm");

        run.Ticks(4);
        Assert.Single(run.Sounds, sound => sound.Clip == "interface/confirm");
    }

    [Fact]
    public void One_turned_off_does_not_fill()
    {
        int quits = 0;
        using var run = Run(_ => Quit(() => quits++, off: true));
        PressMouse(run);
        run.Ticks(Needed * 2);

        Assert.Equal(0, quits);
        Assert.Equal("0", run.Element("quit").Value);
    }

    [Fact]
    public void A_holdable_draws_its_own_face_from_how_full_it_is()
    {
        int quits = 0;
        var seen = new List<HoldState>();
        using var run = Run(_ => FocusTests.Corner(new Holdable(state =>
        {
            seen.Add(state);
            return new Rectangle().Frame(80f, 30f);
        }, () => quits++, 0.5f) { Label = "Quit" }.Id("quit")));
        PressMouse(run);
        run.Ticks(Needed / 2);

        Assert.True(seen[^1].Pressed);
        Assert.InRange(seen[^1].Progress, 0.2f, 0.6f);
        Assert.Equal(0, quits);

        run.Ticks(Needed);
        Assert.Equal(1, quits);
        Assert.Equal("1", run.Element("quit").Value);

        run.Input.Release(MouseButton.Left);
        run.Ticks(30);
        Assert.False(seen[^1].Pressed);
        Assert.Equal(0f, seen[^1].Progress);
    }

    private static UiView Keyed(Action quit, UiView? beside = null) => FocusTests.Corner(new VStack
    {
        beside,
        new HoldButton("Delete", quit, 0.5f) { Key = Key.Delete }.Id("quit"),
    });

    [Fact]
    public void Holding_its_key_fills_it_without_focus_and_the_game_does_not_see_the_key()
    {
        int quits = 0;
        using var run = Run(game =>
        {
            game.Watch = input => input.Pressed(Key.Delete);
            return Keyed(() => quits++);
        });
        run.Input.Hold(Key.Delete);

        run.Ticks(Needed - 2);
        Assert.Equal(0, quits);

        run.Ticks(4);
        Assert.Equal(1, quits);
        Assert.Equal(0, run.Game.Reads);

        run.Ticks(Needed * 2);
        Assert.Equal(1, quits);
    }

    [Fact]
    public void A_tap_of_its_key_does_nothing_and_empties_it()
    {
        int quits = 0;
        using var run = Run(_ => Keyed(() => quits++));
        run.Input.Hold(Key.Delete);
        run.Ticks(Needed / 2);
        run.Input.Release(Key.Delete);
        run.Ticks(Needed * 2);

        Assert.Equal(0, quits);
        Assert.Equal("0", run.Element("quit").Value);
    }

    [Fact]
    public void Its_key_goes_to_a_focused_text_field_even_after_a_tap_of_it_outside()
    {
        int quits = 0;
        string name = "Ada";
        using var run = Run(_ => Keyed(() => quits++, new TextField("Name", name, typed => name = typed).Frame(width: 200f).Id("name")));
        PointerGame.Press(run, Key.Delete);
        var field = run.FrameOf("name");
        run.Input.MoveMouse(new Vector2(field.X + 2f, field.Y + field.Height / 2f));
        run.Ticks(1);
        run.Input.Press(MouseButton.Left);
        run.Ticks(2);

        run.Input.Hold(Key.Delete);
        run.Ticks(Needed * 2);

        Assert.Equal(0, quits);
        Assert.Equal("0", run.Element("quit").Value);
        Assert.Equal(2, name.Length);
    }

    [Fact]
    public void Holding_its_key_on_after_it_runs_does_not_start_the_next_hold()
    {
        var done = new List<string>();
        using var run = Run(_ => FocusTests.Corner(new VStack
        {
            done.Contains("one") ? null : new HoldButton("One", () => done.Add("one"), 0.5f) { Key = Key.Delete }.Id("one"),
            new HoldButton("Two", () => done.Add("two"), 0.5f) { Key = Key.Delete }.Id("two"),
        }));
        run.Input.Hold(Key.Delete);
        run.Ticks(Needed + 2);
        Assert.Equal(["one"], done);

        for (int i = 0; i < Needed * 2; i++)
        {
            run.Input.Repeat(Key.Delete);
            run.Ticks(1);
        }

        Assert.Equal(["one"], done);
    }

    [Fact]
    public void Its_key_holds_the_focused_hold_before_the_first_in_the_layer()
    {
        var done = new List<string>();
        using var run = Run(_ => FocusTests.Corner(new VStack
        {
            new HoldButton("One", () => done.Add("one"), 0.5f) { Key = Key.Delete }.Id("one"),
            new HoldButton("Two", () => done.Add("two"), 0.5f) { Key = Key.Delete }.Id("two"),
        }));
        PointerGame.Press(run, Key.Tab);
        PointerGame.Press(run, Key.Tab);

        run.Input.Hold(Key.Delete);
        run.Ticks(Needed + 2);

        Assert.Equal(["two"], done);
    }

    [Fact]
    public void A_popup_opening_over_its_hold_lets_it_go()
    {
        int quits = 0;
        bool open = false;
        using var run = Run(_ => Keyed(() => quits++).Sheet(open, () => open = false, new Button("Resume")));
        run.Input.Hold(Key.Delete);
        run.Ticks(Needed / 2);

        open = true;
        run.Ticks(Needed * 2);

        Assert.Equal(0, quits);
        Assert.Equal("0", run.Element("quit").Value);
    }
}
