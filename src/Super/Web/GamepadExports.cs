using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace Super;

/// <summary>
/// The first gamepad, which the page reads each frame and sends as <see cref="Sticks"/> then <see cref="Polled"/>. Its
/// name comes through <see cref="Named"/> only when it changes, so a frame's poll passes no string.
/// </summary>
[SupportedOSPlatform("browser")]
internal static partial class GamepadExports
{
    private static DomGamepad? _gamepad;

    private static DomGamepad Gamepad => _gamepad ?? throw new InvalidOperationException("The game hasn't started yet.");

    public static void Use(DomGamepad gamepad) => _gamepad = gamepad;

    [JSExport]
    internal static void Named(string? name) => Gamepad.Name = name;

    [JSExport]
    internal static void Sticks(double leftX, double leftY, double rightX, double rightY) =>
        Gamepad.Sticks((float)leftX, (float)leftY, (float)rightX, (float)rightY);

    [JSExport]
    internal static void Polled(bool connected, int buttons, double leftTrigger, double rightTrigger) =>
        Gamepad.Polled(connected, buttons, (float)leftTrigger, (float)rightTrigger);
}
