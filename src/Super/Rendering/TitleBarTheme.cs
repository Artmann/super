using System.Runtime.InteropServices;

namespace Super;

/// <summary>Makes a window's title bar dark or light as the player's Windows app theme is.</summary>
internal static partial class TitleBarTheme
{
    private const int UseImmersiveDarkMode = 20;
    // The same attribute on Windows 10 before 20H1.
    private const int UseImmersiveDarkModeBefore20H1 = 19;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;

    /// <summary>Whether Windows is set to dark apps. Light when it can't tell, as Windows is by default.</summary>
    public static bool SystemIsDark()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
            @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
    }

    /// <summary>Sets the title bar dark or light and redraws the frame, so a window on screen changes at once.</summary>
    public static void Apply(nint window, bool dark)
    {
        int value = dark ? 1 : 0;
        if (DwmSetWindowAttribute(window, UseImmersiveDarkMode, ref value, sizeof(int)) != 0)
        {
            DwmSetWindowAttribute(window, UseImmersiveDarkModeBefore20H1, ref value, sizeof(int));
        }

        SetWindowPos(window, 0, 0, 0, 0, 0, SwpNoSize | SwpNoMove | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
    }

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}

/// <summary>
/// Makes a window's title bar dark or light as the Windows app theme is, and follows the theme when the player changes
/// it, checking every two seconds.
/// </summary>
internal sealed class TitleBarFollower(nint window)
{
    private bool? _dark;
    private long _nextCheck;

    public void Follow()
    {
        if (Environment.TickCount64 < _nextCheck)
        {
            return;
        }

        _nextCheck = Environment.TickCount64 + 2000;
        bool dark = TitleBarTheme.SystemIsDark();
        if (dark != _dark)
        {
            _dark = dark;
            TitleBarTheme.Apply(window, dark);
        }
    }
}
