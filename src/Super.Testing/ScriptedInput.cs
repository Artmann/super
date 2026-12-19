using System.Numerics;
using Super.Ui;

namespace Super.Testing;

/// <summary>
/// Input a test plays into a headless game. Everything queued lands on the next tick,
/// through the same path the window uses, so a tap or a hold behaves exactly as it
/// would for a player. Actions can be played directly too, so rebinding doesn't
/// break tests.
/// </summary>
public sealed class ScriptedInput
{
    private readonly Input _input;
    private readonly Func<Type, object> _resolve;
    private readonly UiTree _ui;
    private readonly InputScript _tape = new();
    private readonly float[] _axes = NewAxes();
    private readonly bool[] _buttons = new bool[Input.GamepadButtonCount];
    private string? _gamepadName;

    internal ScriptedInput(Input input, Func<Type, object> resolve, UiTree ui)
    {
        _input = input;
        _resolve = resolve;
        _ui = ui;
    }

    /// <summary>Sticks centred and triggers released, which a pad reports as -1.</summary>
    private static float[] NewAxes()
    {
        float[] axes = new float[Input.GamepadAxisCount];
        axes[4] = -1f;
        axes[5] = -1f;
        return axes;
    }

    /// <summary>
    /// Plugs in a pad that calls itself this, such as "Xbox Controller" or "PS5 Controller", so
    /// <see cref="GamepadInput.Family"/> and the button prompts follow it. It doesn't make the gamepad the device
    /// in use until a button or stick is.
    /// </summary>
    public void ConnectGamepad(string name) => Queue(input =>
    {
        _gamepadName = name;
        input.Gamepad.Polled(true, _axes, _buttons, _gamepadName);
    });

    /// <summary>A tap: down and up before the next tick, so it's pressed on that tick and released on the one after.</summary>
    public void Press(Key key)
    {
        Hold(key);
        Release(key);
    }

    /// <summary>Holds the key down until <see cref="Release(Key)"/>.</summary>
    public void Hold(Key key) => Queue(input => input.KeyDown(key));

    public void Release(Key key) => Queue(input => input.KeyUp(key));

    /// <summary>One repeat of a held key, as the system sends while it stays down.</summary>
    public void Repeat(Key key) => Queue(input => input.Keys.Repeated(key));

    public void Press(MouseButton button)
    {
        Hold(button);
        Release(button);
    }

    public void Hold(MouseButton button) => Queue(input => input.Mouse.Feed.MouseButtonDown(button));

    public void Release(MouseButton button) => Queue(input => input.Mouse.Feed.MouseButtonUp(button));

    /// <summary>Takes the cursor off the window.</summary>
    public void LeaveWindow() => Queue(input => input.Mouse.Feed.MouseLeftWindow());

    /// <summary>The player switching to another window, so <see cref="WindowInput.HasFocus"/> is false from the next tick.</summary>
    public void LoseFocus() => Queue(input => input.Window.FocusChanged(false));

    /// <summary>The player coming back to the game's window.</summary>
    public void GainFocus() => Queue(input => input.Window.FocusChanged(true));

    public void Press(GamepadButton button)
    {
        Hold(button);
        Release(button);
    }

    public void Hold(GamepadButton button) => Queue(input =>
    {
        _buttons[(int)button] = true;
        input.Gamepad.Polled(true, _axes, _buttons, _gamepadName);
    });

    public void Release(GamepadButton button) => Queue(input =>
    {
        _buttons[(int)button] = false;
        input.Gamepad.Polled(true, _axes, _buttons, _gamepadName);
    });

    /// <summary>Puts the cursor here, in the pixels the interface lays itself out in.</summary>
    public void MoveMouse(Vector2 position) => Queue(input => input.Mouse.Feed.MouseMoved(position));

    /// <summary>
    /// Moves the cursor at once, as the window does between ticks, so the next frame sees it in <see cref="View.Pointer"/>.
    /// <see cref="MouseInput.Position"/> keeps the last tick's place until the next tick.
    /// </summary>
    public void MoveMouseNow(Vector2 position) => _input.Mouse.Feed.MouseMoved(position);

    /// <summary>Clicks a button, after moving the cursor if a position is given.</summary>
    public void Click(MouseButton button, Vector2? at = null)
    {
        if (at is { } position)
        {
            MoveMouse(position);
        }

        Press(button);
    }

    /// <summary>
    /// Moves the cursor to the middle of the view given this id with <see cref="UiExtensions.Id"/>,
    /// and clicks the left button. The view is looked up on the next tick, in the layout last shown.
    /// </summary>
    public void Click(object id)
    {
        Queue((input, ui) => input.Mouse.Feed.MouseMoved(ui.ScreenMiddle(id)));
        Press(MouseButton.Left);
    }

    /// <summary>Puts a finger down here, in the pixels the interface lays itself out in, until <see cref="TouchUp"/>.</summary>
    public void TouchDown(Vector2 position, int finger = 0) => Queue(input => input.Touches.Feed.Down(finger, position));

    /// <summary>Moves a finger that's down to here.</summary>
    public void TouchMove(Vector2 position, int finger = 0) => Queue(input => input.Touches.Feed.Moved(finger, position));

    public void TouchUp(int finger = 0) => Queue(input => input.Touches.Feed.Up(finger));

    /// <summary>The system taking a finger away, as when a system gesture starts. It lifts without tapping.</summary>
    public void TouchCancel(int finger = 0) => Queue(input => input.Touches.Feed.Cancelled(finger));

    /// <summary>A finger down here and up again before the next tick.</summary>
    public void Tap(Vector2 position)
    {
        TouchDown(position);
        TouchUp();
    }

    /// <summary>Taps the middle of the view given this id with <see cref="UiExtensions.Id"/>, looked up on the next tick.</summary>
    public void Tap(object id)
    {
        Queue((input, ui) => input.Touches.Feed.Down(0, ui.ScreenMiddle(id)));
        TouchUp();
    }

    public void Scroll(float notches) => Queue(input => input.Mouse.Feed.Scrolled(notches));

    public void Type(string text) => Queue(input =>
    {
        foreach (char character in text)
        {
            input.Keys.Typed(character);
        }
    });

    /// <summary>Holds a stick here until set again. Forward is positive y, and the dead zone applies as for a real pad.</summary>
    public void Stick(GamepadStick stick, Vector2 value) => Queue(input =>
    {
        int first = (int)stick * 2;
        _axes[first] = value.X;
        _axes[first + 1] = -value.Y;
        input.Gamepad.Polled(true, _axes, _buttons, _gamepadName);
    });

    /// <summary>Holds a trigger at this pull, from 0 to 1, until set again.</summary>
    public void Trigger(GamepadTrigger trigger, float value) => Queue(input =>
    {
        _axes[4 + (int)trigger] = value * 2f - 1f;
        input.Gamepad.Polled(true, _axes, _buttons, _gamepadName);
    });

    /// <summary>Performs the action for exactly one tick, whatever it's bound to.</summary>
    public void Press<TControl>(TControl control)
        where TControl : struct, Enum
    {
        var actions = Actions<TControl>();
        Queue(_ => actions.Override(control, Vector2.Zero, button: true));
        Queue(_ => actions.ClearOverride(control), ticksFromNow: 1);
    }

    /// <summary>Keeps the action going until <see cref="Release{TControl}"/>.</summary>
    public void Hold<TControl>(TControl control)
        where TControl : struct, Enum
    {
        var actions = Actions<TControl>();
        Queue(_ => actions.Override(control, Vector2.Zero, button: true));
    }

    /// <summary>Keeps the action at this vector until <see cref="Release{TControl}"/>.</summary>
    public void Hold<TControl>(TControl control, Vector2 vector)
        where TControl : struct, Enum
    {
        var actions = Actions<TControl>();
        Queue(_ => actions.Override(control, vector, button: false));
    }

    public void Release<TControl>(TControl control)
        where TControl : struct, Enum
    {
        var actions = Actions<TControl>();
        Queue(_ => actions.ClearOverride(control));
    }

    /// <summary>Feeds everything due on this tick into the game's input, just before the tick rolls.</summary>
    internal void Play(long tick) => _tape.Play(tick, _input, _ui);

    private void Queue(Action<Input> apply, long ticksFromNow = 0) => _tape.Then(apply, ticksFromNow);

    private void Queue(Action<Input, UiTree> apply) => _tape.Then(apply);

    private Actions<TControl> Actions<TControl>()
        where TControl : struct, Enum =>
        (Actions<TControl>)_resolve(typeof(Actions<TControl>));
}
