using System.Numerics;

namespace Super.Tests.Web;

public class DomInputTests
{
    private static (Input Input, DomInput Dom) Create(GameStats? stats = null)
    {
        var input = new Input { Tick = { Readable = true } };
        return (input, new DomInput(input, stats ?? new GameStats()));
    }

    // No browser names these, so a game in a browser can't hear them.
    private static readonly Key[] WithoutDomCode = [Key.World2, Key.F25];

    [Fact]
    public void Every_key_has_a_DOM_code()
    {
        var reached = new HashSet<Key>();
        foreach (string code in DomKeys.Codes)
        {
            Assert.True(DomKeys.TryMap(code, out var key), code);
            reached.Add(key);
        }

        var missing = Enum.GetValues<Key>().Except(reached).Order().ToArray();

        Assert.Equal(WithoutDomCode.Order(), missing);
    }

    [Theory]
    [InlineData("KeyA", Key.A)]
    [InlineData("KeyZ", Key.Z)]
    [InlineData("Digit1", Key.D1)]
    [InlineData("ArrowLeft", Key.Left)]
    [InlineData("ShiftLeft", Key.LeftShift)]
    [InlineData("ControlRight", Key.RightControl)]
    [InlineData("Numpad7", Key.KeyPad7)]
    [InlineData("NumpadEnter", Key.KeyPadEnter)]
    [InlineData("IntlBackslash", Key.World1)]
    [InlineData("MetaLeft", Key.LeftSuper)]
    [InlineData("ContextMenu", Key.Menu)]
    [InlineData("Quote", Key.Apostrophe)]
    [InlineData("Backquote", Key.GraveAccent)]
    [InlineData("BracketLeft", Key.LeftBracket)]
    [InlineData("F24", Key.F24)]
    public void Codes_map_to_keys_by_where_they_sit(string code, Key expected)
    {
        Assert.True(DomKeys.TryMap(code, out var key));
        Assert.Equal(expected, key);
    }

    [Theory]
    [InlineData("Lang1")]
    [InlineData("")]
    [InlineData("keya")]
    public void An_unknown_code_is_no_key(string code)
    {
        Assert.False(DomKeys.TryMap(code, out _));
    }

    [Fact]
    public void A_key_down_and_up_reach_the_game()
    {
        var (input, dom) = Create();

        dom.KeyDown("KeyW", repeat: false);
        input.Roll();
        Assert.True(input.Pressed(Key.W));

        dom.KeyUp("KeyW");
        input.Roll();
        Assert.True(input.Released(Key.W));
        Assert.False(input.Down(Key.W));
    }

    [Fact]
    public void A_repeated_key_is_a_repeat_not_a_press()
    {
        var (input, dom) = Create();
        input.Keys.Routes = true;

        dom.KeyDown("KeyA", repeat: false);
        dom.KeyDown("KeyA", repeat: true);

        Assert.Equal([KeyEventKind.Down, KeyEventKind.Repeat], input.Keys.Events.Select(e => e.Kind));
    }

    [Fact]
    public void The_stats_key_never_reaches_the_game()
    {
        var stats = new GameStats();
        var (input, dom) = Create(stats);

        dom.KeyDown("F3", repeat: false);
        input.Roll();

        Assert.True(stats.Shown);
        Assert.False(input.Down(Key.F3));
    }

    [Fact]
    public void Typed_text_reaches_the_game()
    {
        var (input, dom) = Create();

        dom.Typed("é");
        dom.Typed("😀");
        input.Roll();

        Assert.Equal("é😀", input.Typed);
    }

    [Theory]
    [InlineData(1, MouseButton.Left)]
    [InlineData(2, MouseButton.Right)]
    [InlineData(4, MouseButton.Middle)]
    [InlineData(8, MouseButton.Button4)]
    [InlineData(16, MouseButton.Button5)]
    public void Mouse_buttons_map_from_the_DOM_buttons_bits(int buttons, MouseButton expected)
    {
        var (input, dom) = Create();

        dom.MouseButtons(buttons);
        input.Roll();

        Assert.Equal([expected], Enum.GetValues<MouseButton>().Where(input.Down));
    }

    [Fact]
    public void A_mouse_button_past_the_last_is_ignored()
    {
        var (input, dom) = Create();

        dom.MouseButtons(1 << 20);
        input.Roll();

        Assert.All(Enum.GetValues<MouseButton>(), button => Assert.False(input.Down(button)));
    }

    // A browser sends pointerdown for the first button and pointerup for the last; the ones between come only as a
    // change in the buttons held.
    [Fact]
    public void A_second_button_pressed_and_let_go_while_one_is_held_reaches_the_game()
    {
        var (input, dom) = Create();
        dom.MouseButtons(1);
        input.Roll();

        dom.MouseButtons(1 | 2);
        input.Roll();
        Assert.True(input.Pressed(MouseButton.Right));
        Assert.True(input.Down(MouseButton.Left));

        dom.MouseButtons(2);
        input.Roll();
        Assert.True(input.Released(MouseButton.Left));
        Assert.True(input.Down(MouseButton.Right));

        dom.MouseButtons(0);
        input.Roll();
        Assert.True(input.Released(MouseButton.Right));
    }

    [Fact]
    public void The_mouse_moves_in_canvas_pixels()
    {
        var (input, dom) = Create();

        dom.MouseMoved(120f, 45f);
        input.Roll();

        Assert.Equal(new Vector2(120f, 45f), input.Mouse.Position);
    }

    [Fact]
    public void The_page_hears_of_each_cursor_change_once()
    {
        var (input, dom) = Create();

        Assert.Null(dom.CursorChange());

        input.Mouse.HideCursor = true;
        Assert.Equal(1, dom.CursorChange());
        Assert.Null(dom.CursorChange());

        input.Mouse.Locked = true;
        Assert.Equal(2, dom.CursorChange());

        input.Mouse.Locked = false;
        input.Mouse.HideCursor = false;
        Assert.Equal(0, dom.CursorChange());
        Assert.Null(dom.CursorChange());
    }

    [Theory]
    [InlineData(100.0, 0, -1f)]
    [InlineData(3.0, 1, -1f)]
    [InlineData(1.0, 2, -1f)]
    [InlineData(-100.0, 0, 1f)]
    [InlineData(250.0, 0, -2.5f)]
    public void A_wheel_notch_scrolls_one_step_up_or_down(double deltaY, int deltaMode, float expected)
    {
        var (input, dom) = Create();

        dom.Wheel(deltaY, deltaMode);
        input.Roll();

        Assert.Equal(expected, input.Mouse.Scroll, 0.0001f);
    }

    [Fact]
    public void Losing_focus_lets_go_of_held_keys()
    {
        var (input, dom) = Create();
        dom.KeyDown("KeyD", repeat: false);
        dom.MouseButtons(1);
        input.Roll();
        Assert.True(input.Down(Key.D));
        Assert.True(input.Down(MouseButton.Left));

        dom.FocusChanged(false);
        input.Roll();

        Assert.False(input.Down(Key.D));
        Assert.False(input.Down(MouseButton.Left));
        Assert.False(input.Window.HasFocus);
    }

    [Fact]
    public void A_key_let_go_before_focus_is_lost_isnt_let_go_twice()
    {
        var (input, dom) = Create();
        input.Keys.Routes = true;
        dom.KeyDown("KeyD", repeat: false);
        dom.KeyUp("KeyD");

        dom.FocusChanged(false);

        Assert.Equal([KeyEventKind.Down, KeyEventKind.Up], input.Keys.Events.Select(e => e.Kind));
    }

    [Fact]
    public void A_finger_down_is_a_touch_where_it_landed()
    {
        var (input, dom) = Create();

        dom.TouchDown(7, 10f, 20f);
        input.Roll();

        var touch = Assert.Single(input.Touches);
        Assert.Equal(new Vector2(10f, 20f), touch.Position);
    }

    [Fact]
    public void A_polled_gamepad_reaches_the_game()
    {
        var (input, _) = Create();
        var gamepad = new DomGamepad(input) { Name = "Xbox Wireless Controller" };
        int buttons = 1 << (int)GamepadButton.South | 1 << (int)GamepadButton.DPadLeft;

        gamepad.Sticks(1, 0, 0, -1);
        gamepad.Polled(true, buttons, -1, 1);
        input.Roll();

        Assert.True(input.Down(GamepadButton.South));
        Assert.True(input.Down(GamepadButton.DPadLeft));
        Assert.False(input.Down(GamepadButton.East));
        Assert.Equal(1f, input.Gamepad.Stick(GamepadStick.Left).X, 0.001f);
        // The page sends the stick pushed up as -1, as browsers do; the game reads up as positive.
        Assert.Equal(1f, input.Gamepad.Stick(GamepadStick.Right).Y, 0.001f);
        Assert.Equal(0f, input.Gamepad.Trigger(GamepadTrigger.Left), 0.001f);
        Assert.Equal(1f, input.Gamepad.Trigger(GamepadTrigger.Right), 0.001f);
        Assert.Equal("Xbox Wireless Controller", input.Gamepad.Name);
    }

    [Fact]
    public void Logged_input_says_each_event()
    {
        var (_, dom) = Create();
        var log = new StringWriter();
        dom.Log = log;

        dom.KeyDown("KeyA", repeat: false);
        dom.KeyUp("KeyA");
        dom.MouseButtons(2);
        dom.MouseButtons(0);
        dom.KeyDown("Lang1", repeat: false);
        dom.FocusChanged(false);
        dom.FocusChanged(true);

        Assert.Equal(["input: key down A", "input: key up A", "input: mouse down Right", "input: mouse up Right",
                "input: key down Lang1 (no key)", "input: focus lost", "input: focus gained"],
            log.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
    }
}
