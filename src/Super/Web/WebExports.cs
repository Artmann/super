using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

namespace Super;

/// <summary>
/// The page's way into the game, and the game's one call out to the page. The page's <c>loader.js</c> calls these with
/// each animation frame and when the tab hides, shows or resizes; DOM events go through <see cref="DomExports"/> and the
/// gamepad through <see cref="GamepadExports"/>, and sound goes out through <see cref="WebSpeakers"/>. These four are
/// the only files in Super that talk to JavaScript; the renderer talks to WebGPU through its own, in
/// <c>Rendition.Gpu.Web</c>.
/// </summary>
[SupportedOSPlatform("browser")]
internal static partial class WebExports
{
    private static BrowserPlay? _play;

    private static BrowserPlay Play => _play ?? throw new InvalidOperationException("The game hasn't started yet.");

    /// <summary>Keeps the game the page plays, and tells the page to start its frames.</summary>
    public static void Begin(BrowserPlay play, DomInput input, DomGamepad gamepad)
    {
        _play = play;
        DomExports.Use(input);
        GamepadExports.Use(gamepad);
        Start();
    }

    [JSImport("start", "super")]
    private static partial void Start();

    [JSExport]
    internal static void Frame(double milliseconds) => Play.Frame(milliseconds);

    [JSExport]
    internal static void Hidden() => Play.Hidden();

    [JSExport]
    internal static void Shown() => Play.Shown();

    [JSExport]
    internal static void Resized(int width, int height) => Play.Resized(width, height);

    /// <summary>For the page's <c>?shot=</c>: plays the ticks and leaves the settled picture in the canvas.</summary>
    [JSExport]
    internal static void Shot(int ticks) => Play.Shot(ticks);
}
