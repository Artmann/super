using System.Numerics;

namespace Super;

/// <summary>Whether the gamepad is in the player's hands, by what the polls of it say.</summary>
internal sealed class GamepadUse
{
    // Where the triggers were when they last counted as moved. At rest they're at -1.
    private Vector2 _triggers = new(-1f);

    /// <summary>Whether the last poll found a gamepad.</summary>
    public bool Connected { get; private set; }

    /// <summary>
    /// Whether the last poll found the pad in use: a button held, a stick past its dead zone, a trigger that moved, or a
    /// pad that was just plugged in or pulled out. A stick that trembles at rest isn't.
    /// </summary>
    public bool InUse { get; private set; }

    /// <summary>Takes in a poll, with the axes and buttons <see cref="GamepadInput.Polled"/> gets.</summary>
    public void Polled(bool connected, ReadOnlySpan<float> axes, ReadOnlySpan<bool> buttons, float deadZone)
    {
        bool plugged = connected != Connected;
        Connected = connected;
        InUse = plugged || (connected && (buttons.Contains(true) || Pushed(axes[..2], deadZone) || Pushed(axes[2..4], deadZone) || TriggerMoved(axes)));
    }

    private static bool Pushed(ReadOnlySpan<float> stick, float deadZone) => new Vector2(stick).Length() > deadZone;

    // Moved, and not pulled, since some drivers report a trigger half pulled until it's first touched. It's compared with
    // where it last counted as moved, so a slow pull counts too.
    private bool TriggerMoved(ReadOnlySpan<float> axes)
    {
        const float tremble = 0.02f;
        var triggers = new Vector2(axes[4..6]);
        if (Vector2.Distance(triggers, _triggers) <= tremble)
        {
            return false;
        }

        _triggers = triggers;
        return true;
    }
}
