using Rendition;
using Silk.NET.GLFW;

namespace Super;

/// <summary>The operating system's window, made with GLFW, which the renderer draws into.</summary>
internal sealed unsafe class OsWindow : IDisposable
{
    /// <summary>The window's handle on Windows, and zero elsewhere.</summary>
    private readonly nint _win32Handle;

    /// <summary>
    /// Whether the window is drawn at one pixel per point: a hidden window on a Mac, which asks for no Retina pixels.
    /// GLFW still reports the Retina size for it, but its Metal layer draws at the size asked for.
    /// </summary>
    private readonly bool _onePixelPerPoint;

    public OsWindow(WindowSetup setup)
    {
        bool hidden = setup.Hidden;
        GlfwApi = Glfw.GetApi();
        StartGlfw(GlfwApi, hidden, setup.Backends);
        _onePixelPerPoint = hidden && OperatingSystem.IsMacOS();

        // Windows shrinks a window whose title bar would push it past the screen's height,
        // and a hidden window should come out at exactly the size that was asked for.
        // A window with no screen to fill (a screenshot, a recording) keeps the size that was asked for, so it ignores both options.
        // A window inside another program's fills it, with no title bar or border of its own.
        Embedded = OpensInside(setup);
        if (Embedded)
        {
            setup = setup with { Maximized = false, Borderless = true };
        }

        bool maximized = setup.Maximized && !hidden;
        SetHints(decorated: !hidden && !setup.Borderless, maximized);
        NativeWindow = GlfwApi.CreateWindow(setup.Width, setup.Height, setup.Title, null, null);
        if (NativeWindow is null)
        {
            GlfwApi.Terminate();
            throw new InvalidOperationException("Could not create a window.");
        }

        _win32Handle = OperatingSystem.IsWindows() ? new GlfwNativeWindow(GlfwApi, NativeWindow).Win32?.Hwnd ?? 0 : 0;

        TitleBar = _win32Handle != 0 && !Embedded ? new TitleBarFollower(_win32Handle) : null;

        if (!hidden)
        {
            // Before it's shown, so it never flashes a light title bar.
            TitleBar?.Follow();
            Show(setup.ParentWindow, maximized);
        }
    }

    /// <summary>
    /// Whether the window opens inside the window <c>--parent-window</c> names: only on Windows, only for a window
    /// someone sees, and only when that window is there. When it isn't, the game opens its own and says so.
    /// </summary>
    private static bool OpensInside(WindowSetup setup)
    {
        if (setup.ParentWindow == 0 || setup.Hidden || !OperatingSystem.IsWindows())
        {
            return false;
        }

        if (!ChildWindow.Exists(setup.ParentWindow))
        {
            Console.Error.WriteLine($"--parent-window: there's no window {setup.ParentWindow} to open in, so the game opens its own.");
            return false;
        }

        return true;
    }

    private void SetHints(bool decorated, bool maximized)
    {
        GlfwApi.WindowHint(WindowHintBool.Decorated, decorated);
        GlfwApi.WindowHint(WindowHintBool.Maximized, maximized);

        // A window inside another program's waits to be clicked before it takes the keyboard.
        GlfwApi.WindowHint(WindowHintBool.FocusOnShow, !Embedded);
    }

    /// <summary>
    /// Shows the window in its place. A maximized window is already there, and centring it would pull it off the
    /// corner. One inside another program's window moves in there first, so it never shows on its own.
    /// </summary>
    private void Show(nint parent, bool maximized)
    {
        if (Embedded)
        {
            ChildWindow.Embed(_win32Handle, parent);
        }
        else if (!maximized)
        {
            CentreOnScreen(GlfwApi, NativeWindow);
        }

        GlfwApi.ShowWindow(NativeWindow);

        // Left to itself Windows cascades new windows down the screen. This centres the window, title bar
        // and all, in the primary monitor's work area, and keeps the title bar on screen if it doesn't fit.
        static void CentreOnScreen(Glfw glfw, WindowHandle* window)
        {
            var monitor = glfw.GetPrimaryMonitor();
            if (monitor is null)
            {
                return;
            }

            glfw.GetMonitorWorkarea(monitor, out int areaX, out int areaY, out int areaWidth, out int areaHeight);
            glfw.GetWindowFrameSize(window, out int left, out int top, out int right, out int bottom);
            glfw.GetWindowSize(window, out int width, out int height);
            int x = areaX + (areaWidth - (left + width + right)) / 2 + left;
            int y = areaY + Math.Max(0, (areaHeight - (top + height + bottom)) / 2) + top;
            glfw.SetWindowPos(window, x, y);
        }
    }

    public Glfw GlfwApi { get; }

    /// <summary>
    /// Whether the window is inside another program's, as <c>--parent-window</c> asks. That program sizes it, so it
    /// ignores the game's own requests for a size or fullscreen.
    /// </summary>
    public bool Embedded { get; }

    public WindowHandle* NativeWindow { get; }

    /// <summary>
    /// Whether the player asked to close the window, or the program it's inside closed and took the window with it.
    /// </summary>
    public bool ShouldClose => GlfwApi.WindowShouldClose(NativeWindow) || (Embedded && !ChildWindow.Exists(_win32Handle));

    /// <summary>
    /// Whether the window has the keyboard, rather than another window on the desktop. On Windows GLFW counts a window
    /// as focused when it's active in its own thread, which a window that opened behind another app is, so there the
    /// window must also be the one in front. Otherwise a game started in the background would lock the cursor that the
    /// player is using in another app. GLFW never counts a window inside another program's as focused, since only a
    /// top-level window can be active, so that one has the keyboard when it's focused in its thread and the program's
    /// window is in front.
    /// </summary>
    public bool HasFocus => Embedded
        ? ChildWindow.HasKeyboard(_win32Handle) && ChildWindow.InFront(ChildWindow.Root(_win32Handle))
        : GlfwApi.GetWindowAttrib(NativeWindow, WindowAttributeGetter.Focused)
            && (!OperatingSystem.IsWindows() || ChildWindow.InFront(_win32Handle));

    /// <summary>
    /// Gives the window the keyboard when it's clicked inside another program's window, where Windows only activates
    /// that program's window.
    /// </summary>
    public void FocusOnClick()
    {
        if (Embedded && !ChildWindow.HasKeyboard(_win32Handle))
        {
            ChildWindow.Focus(_win32Handle);
        }
    }

    /// <summary>
    /// Keeps the title bar as the Windows app theme is. Null elsewhere than Windows, and for a window inside another
    /// program's, which has no title bar of its own.
    /// </summary>
    public TitleBarFollower? TitleBar { get; }

    /// <summary>The window's size in pixels, which is what the renderer draws.</summary>
    public (int Width, int Height) FramebufferSize()
    {
        // GLFW measures a Mac window's pixels from the screen, Retina or not, while the swapchain is made for its Metal
        // layer. Were they to differ, every frame would rebuild the swapchain to match.
        int width;
        int height;
        if (_onePixelPerPoint)
        {
            GlfwApi.GetWindowSize(NativeWindow, out width, out height);
        }
        else
        {
            GlfwApi.GetFramebufferSize(NativeWindow, out width, out height);
        }

        return (width, height);
    }

    /// <summary>
    /// How many pixels the window has for each unit of its size: 2 on a Mac's Retina screen, where the window is sized
    /// in points, and 1 elsewhere, and in a hidden window, which asks for no Retina pixels.
    /// </summary>
    public float PixelsPerPoint
    {
        get
        {
            GlfwApi.GetWindowSize(NativeWindow, out int windowWidth, out _);
            var (framebufferWidth, _) = FramebufferSize();
            return windowWidth > 0 && framebufferWidth > 0 ? (float)framebufferWidth / windowWidth : 1f;
        }
    }

    /// <summary>Hands the operating system's waiting events to the callbacks.</summary>
    public void PollEvents() => GlfwApi.PollEvents();

    /// <summary>
    /// Starts GLFW, on the Vulkan the renderer uses when Vulkan is any of <paramref name="backends"/>, even after
    /// Direct3D 12, and sets the hints every window shares: no client API, and hidden, so a shown one appears already in
    /// its place rather than jumping there. A window with no client API needs no Vulkan, so when a backend fails to start
    /// and the renderer falls back, the same window serves the next backend, which finds it by its handle.
    /// </summary>
    private static void StartGlfw(Glfw glfw, bool hidden, IReadOnlyList<GpuBackend> backends)
    {
        bool useVulkan = backends.Contains(GpuBackend.Vulkan);
        if (useVulkan)
        {
            glfw.Context.TryGetProcAddress("glfwInitVulkanLoader", out nint initVulkanLoader);
            VulkanLibrary.ShareWithGlfw(initVulkanLoader);
        }

        if (!glfw.Init())
        {
            throw new InvalidOperationException("Could not initialize GLFW.");
        }

        // With another backend in the order, the renderer says why Vulkan couldn't start and moves on, so only a window that
        // has nothing else refuses here.
        if (useVulkan && backends.Count == 1 && !glfw.VulkanSupported())
        {
            glfw.Terminate();
            throw new InvalidOperationException("GLFW found no Vulkan, so it can't make a window to draw in.");
        }

        glfw.WindowHint(WindowHintClientApi.ClientApi, ClientApi.NoApi);
        glfw.WindowHint(WindowHintBool.Visible, false);
        if (hidden && OperatingSystem.IsMacOS())
        {
            // A Retina screen would double a window's pixels, and a picture should be exactly the size asked for.
            const int cocoaRetinaFramebuffer = 0x00023001;
            glfw.WindowHint((WindowHintBool)cocoaRetinaFramebuffer, false);
        }
    }

    /// <summary>Takes the window off the screen. It stays open, so the renderer can still be torn down against it.</summary>
    public void Hide() => GlfwApi.HideWindow(NativeWindow);

    /// <summary>The GLFW window, for the renderer to make its surface from.</summary>
    public nint Handle => (nint)NativeWindow;

    public void Dispose()
    {
        GlfwApi.DestroyWindow(NativeWindow);
        GlfwApi.Terminate();
    }
}
