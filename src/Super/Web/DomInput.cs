using System.Numerics;

namespace Super;

/// <summary>
/// Feeds the page's DOM events into the game's input, as <see cref="WindowInputFeed"/> does for a window. The page
/// listens and calls in here. The stats panel's <see cref="GameStats.ToggleKey"/> belongs to the engine, and the game
/// never sees it. The gamepad has its own <see cref="DomGamepad"/>.
/// </summary>
internal sealed class DomInput(Input input, GameStats stats)
{
    // Pixels and lines a wheel moves for one notch, as browsers commonly report it.
    private const double PixelsPerNotch = 100;
    private const double LinesPerNotch = 3;

    private readonly bool[] _heldKeys = new bool[Input.KeyCount];
    private readonly bool[] _heldButtons = new bool[Input.MouseButtonCount];

    // The cursor the page was last told to show; it starts as the arrow.
    private int _cursor;

    /// <summary>When set, each event is written here as a line, for <c>--log-input</c>.</summary>
    public TextWriter? Log { get; set; }

    /// <summary>
    /// The cursor the game asks for, when that changed since the last call: 0 for the arrow, 1 hidden, and 2 hidden and
    /// locked, from <see cref="MouseInput.Locked"/> and <see cref="MouseInput.HideCursor"/>. Null when it's the same.
    /// </summary>
    public int? CursorChange()
    {
        int cursor = input.Mouse.Locked ? 2 : input.Mouse.HideCursor ? 1 : 0;
        if (cursor == _cursor)
        {
            return null;
        }

        _cursor = cursor;
        return cursor;
    }

    /// <summary>A <c>keydown</c>, with the event's <c>code</c> and whether the browser is repeating a held key.</summary>
    public void KeyDown(string code, bool repeat)
    {
        if (!DomKeys.TryMap(code, out var key))
        {
            Log?.WriteLine($"input: key down {code} (no key)");
            return;
        }

        if (repeat)
        {
            input.Keys.Repeated(key);
            return;
        }

        Log?.WriteLine($"input: key down {key}");
        if (stats.TakeKey(key, pressed: true))
        {
            return;
        }

        _heldKeys[(int)key] = true;
        input.KeyDown(key);
    }

    /// <summary>A <c>keyup</c>, with the event's <c>code</c>.</summary>
    public void KeyUp(string code)
    {
        if (!DomKeys.TryMap(code, out var key))
        {
            return;
        }

        Log?.WriteLine($"input: key up {key}");
        if (stats.TakeKey(key, pressed: false))
        {
            return;
        }

        _heldKeys[(int)key] = false;
        input.KeyUp(key);
    }

    /// <summary>Text the player typed, from a <c>keydown</c>'s <c>key</c> when it is one character, or from a text field.</summary>
    public void Typed(string text)
    {
        foreach (char character in text)
        {
            input.Keys.Typed(character);
        }
    }

    /// <summary>
    /// The mouse buttons held now, as a pointer event's <c>buttons</c>: bit 0 the left, 1 the right, 2 the middle, then
    /// back and forward, which is the window's order. A browser sends <c>pointerdown</c> only for the first button and
    /// <c>pointerup</c> only for the last, so each press and release comes from the bits that changed.
    /// </summary>
    public void MouseButtons(int buttons)
    {
        for (int i = 0; i < _heldButtons.Length; i++)
        {
            bool held = (buttons & (1 << i)) != 0;
            if (held == _heldButtons[i])
            {
                continue;
            }

            var button = (MouseButton)i;
            _heldButtons[i] = held;
            Log?.WriteLine($"input: mouse {(held ? "down" : "up")} {button}");
            if (held)
            {
                input.Mouse.Feed.MouseButtonDown(button);
            }
            else
            {
                input.Mouse.Feed.MouseButtonUp(button);
            }
        }
    }

    /// <summary>The mouse moved, to a point in the canvas's own pixels.</summary>
    public void MouseMoved(float x, float y) => input.Mouse.Feed.MouseMoved(new Vector2(x, y));

    /// <summary>The mouse left the canvas.</summary>
    public void MouseLeft() => input.Mouse.Feed.MouseLeftWindow();

    /// <summary>
    /// A <c>wheel</c> event's <c>deltaY</c> and <c>deltaMode</c>. The browser counts down as positive, in pixels, lines or
    /// pages; the game counts notches, with up as positive, as a window does.
    /// </summary>
    public void Wheel(double deltaY, int deltaMode)
    {
        double notches = deltaMode switch
        {
            0 => deltaY / PixelsPerNotch,
            1 => deltaY / LinesPerNotch,
            _ => deltaY,
        };
        input.Mouse.Feed.Scrolled((float)-notches);
    }

    /// <summary>
    /// The canvas gained or lost focus. Browsers send no <c>keyup</c> for keys held when focus goes, so they are let go
    /// here, or the game would see them held until they were pressed again.
    /// </summary>
    public void FocusChanged(bool focused)
    {
        Log?.WriteLine($"input: focus {(focused ? "gained" : "lost")}");
        if (!focused)
        {
            ReleaseHeld();
        }

        input.Window.FocusChanged(focused);
    }

    /// <summary>A finger touched the canvas, at a point in its own pixels.</summary>
    public void TouchDown(int id, float x, float y) => input.Touches.Feed.Down(id, new Vector2(x, y));

    public void TouchMoved(int id, float x, float y) => input.Touches.Feed.Moved(id, new Vector2(x, y));

    public void TouchUp(int id) => input.Touches.Feed.Up(id);

    public void TouchCancelled(int id) => input.Touches.Feed.Cancelled(id);

    private void ReleaseHeld()
    {
        for (int i = 0; i < _heldKeys.Length; i++)
        {
            if (_heldKeys[i])
            {
                _heldKeys[i] = false;
                input.KeyUp((Key)i);
            }
        }

        for (int i = 0; i < _heldButtons.Length; i++)
        {
            if (_heldButtons[i])
            {
                _heldButtons[i] = false;
                input.Mouse.Feed.MouseButtonUp((MouseButton)i);
            }
        }
    }
}
