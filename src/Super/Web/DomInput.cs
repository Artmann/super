using System.Numerics;

namespace Super;

/// <summary>
/// Feeds the page's DOM events into the game's input, as <see cref="WindowInputFeed"/> does for a window. The page
/// listens and calls in here. The stats panel's <see cref="GameStats.ToggleKey"/> belongs to the engine, and the game
/// never sees it.
/// </summary>
internal sealed class DomInput(Input input, GameStats stats)
{
    // Pixels and lines a wheel moves for one notch, as browsers commonly report it.
    private const double PixelsPerNotch = 100;
    private const double LinesPerNotch = 3;

    private readonly bool[] _heldKeys = new bool[Input.KeyCount];
    private readonly bool[] _heldButtons = new bool[Input.MouseButtonCount];

    /// <summary>When set, each event is written here as a line, for <c>--log-input</c>.</summary>
    public TextWriter? Log { get; set; }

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

    /// <summary>A <c>pointerdown</c> from a mouse, with the event's <c>button</c>.</summary>
    public void MouseDown(int domButton)
    {
        if (!TryMapButton(domButton, out var button))
        {
            return;
        }

        Log?.WriteLine($"input: mouse down {button}");
        _heldButtons[(int)button] = true;
        input.Mouse.Feed.MouseButtonDown(button);
    }

    /// <summary>A <c>pointerup</c> from a mouse, with the event's <c>button</c>.</summary>
    public void MouseUp(int domButton)
    {
        if (!TryMapButton(domButton, out var button))
        {
            return;
        }

        Log?.WriteLine($"input: mouse up {button}");
        _heldButtons[(int)button] = false;
        input.Mouse.Feed.MouseButtonUp(button);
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

    /// <summary>The first gamepad, read from <c>navigator.getGamepads()</c> each frame, in the standard mapping's order.</summary>
    public void GamepadPolled(bool connected, ReadOnlySpan<float> axes, ReadOnlySpan<bool> buttons, string? name) =>
        input.Gamepad.Polled(connected, axes, buttons, name);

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

    // The DOM numbers the middle button 1 and the right 2; a window numbers them the other way round.
    private static bool TryMapButton(int domButton, out MouseButton button)
    {
        int index = domButton switch
        {
            1 => (int)MouseButton.Middle,
            2 => (int)MouseButton.Right,
            _ => domButton,
        };
        button = (MouseButton)index;
        return index >= 0 && index < Input.MouseButtonCount;
    }
}
