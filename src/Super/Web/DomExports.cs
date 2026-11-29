using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace Super;

/// <summary>The page's DOM events, each handed to <see cref="DomInput"/> as it comes.</summary>
[SupportedOSPlatform("browser")]
internal static partial class DomExports
{
    private static DomInput? _input;

    private static DomInput Input => _input ?? throw new InvalidOperationException("The game hasn't started yet.");

    public static void Use(DomInput input) => _input = input;

    [JSExport]
    internal static void KeyDown(string code, bool repeat) => Input.KeyDown(code, repeat);

    [JSExport]
    internal static void KeyUp(string code) => Input.KeyUp(code);

    [JSExport]
    internal static void Typed(string text) => Input.Typed(text);

    [JSExport]
    internal static void MouseDown(int button) => Input.MouseDown(button);

    [JSExport]
    internal static void MouseUp(int button) => Input.MouseUp(button);

    [JSExport]
    internal static void MouseMoved(double x, double y) => Input.MouseMoved((float)x, (float)y);

    [JSExport]
    internal static void MouseLeft() => Input.MouseLeft();

    [JSExport]
    internal static void Wheel(double deltaY, int deltaMode) => Input.Wheel(deltaY, deltaMode);

    [JSExport]
    internal static void FocusChanged(bool focused) => Input.FocusChanged(focused);

    [JSExport]
    internal static void TouchDown(int id, double x, double y) => Input.TouchDown(id, (float)x, (float)y);

    [JSExport]
    internal static void TouchMoved(int id, double x, double y) => Input.TouchMoved(id, (float)x, (float)y);

    [JSExport]
    internal static void TouchUp(int id) => Input.TouchUp(id);

    [JSExport]
    internal static void TouchCancelled(int id) => Input.TouchCancelled(id);
}
