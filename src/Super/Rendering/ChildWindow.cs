using System.Runtime.InteropServices;

namespace Super;

/// <summary>
/// Puts the game's window inside another program's window on Windows, as <c>--parent-window</c> asks: an editor or a
/// launcher that shows the game in a panel of its own.
/// </summary>
internal static partial class ChildWindow
{
    private const int GwlStyle = -16;
    private const nint WsChild = 0x40000000;
    private const nint WsClipSiblings = 0x04000000;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;
    private const uint GaRoot = 2;

    /// <summary>
    /// Makes <paramref name="window"/>, still hidden, a child of <paramref name="parent"/> that fills it. The host sizes
    /// it from then on, as its panel changes.
    /// </summary>
    public static void Embed(nint window, nint parent)
    {
        SetWindowLongPtr(window, GwlStyle, WsChild | WsClipSiblings);
        SetParent(window, parent);
        GetClientRect(parent, out var area);
        SetWindowPos(window, 0, 0, 0, area.Right, area.Bottom, SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
    }

    /// <summary>The top-level window that holds <paramref name="window"/>: the window itself, unless it's a child.</summary>
    public static nint Root(nint window) => GetAncestor(window, GaRoot);

    /// <summary>Whether <paramref name="window"/> is still a window: a host's may be gone, or never have been one.</summary>
    public static bool Exists(nint window) => IsWindow(window);

    /// <summary>Whether <paramref name="window"/> is the one in front on the desktop.</summary>
    public static bool InFront(nint window) => GetForegroundWindow() == window;

    /// <summary>Whether <paramref name="window"/> has the keyboard within its program and the programs it's inside.</summary>
    public static bool HasKeyboard(nint window) => GetFocus() == window;

    /// <summary>Gives <paramref name="window"/> the keyboard, which a child doesn't get from a click by itself.</summary>
    public static void Focus(nint window) => SetFocus(window);

    [StructLayout(LayoutKind.Sequential)]
    private struct Area
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static partial nint SetWindowLongPtr(nint window, int index, nint value);

    [LibraryImport("user32.dll")]
    private static partial nint SetParent(nint window, nint parent);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetClientRect(nint window, out Area area);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [LibraryImport("user32.dll")]
    private static partial nint GetAncestor(nint window, uint flags);

    [LibraryImport("user32.dll")]
    private static partial nint SetFocus(nint window);

    [LibraryImport("user32.dll")]
    private static partial nint GetFocus();

    [LibraryImport("user32.dll")]
    private static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindow(nint window);
}
