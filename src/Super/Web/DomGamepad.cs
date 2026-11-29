namespace Super;

/// <summary>
/// Feeds the first gamepad from <c>navigator.getGamepads()</c> into the game's input, once a frame. The page sends the
/// sticks, then the buttons and triggers, as numbers, so a frame's poll passes no array and no string.
/// </summary>
internal sealed class DomGamepad(Input input)
{
    private readonly float[] _axes = new float[Input.GamepadAxisCount];
    private readonly bool[] _buttons = new bool[Input.GamepadButtonCount];

    /// <summary>The gamepad's <c>id</c>, given when it connects or changes.</summary>
    public string? Name { get; set; }

    /// <summary>The two sticks for this frame, each from -1 to 1, with down as positive.</summary>
    public void Sticks(float leftX, float leftY, float rightX, float rightY)
    {
        _axes[0] = leftX;
        _axes[1] = leftY;
        _axes[2] = rightX;
        _axes[3] = rightY;
    }

    /// <summary>
    /// Ends the frame's poll. The page puts the standard mapping in the order of <see cref="GamepadButton"/>, one bit a
    /// button, and the triggers from -1 at rest to 1 pulled. The sticks are the last ones <see cref="Sticks"/> gave.
    /// </summary>
    public void Polled(bool connected, int buttonBits, float leftTrigger, float rightTrigger)
    {
        for (int i = 0; i < _buttons.Length; i++)
        {
            _buttons[i] = (buttonBits & (1 << i)) != 0;
        }

        _axes[4] = leftTrigger;
        _axes[5] = rightTrigger;
        input.Gamepad.Polled(connected, _axes, _buttons, Name);
    }
}
