using Silk.NET.GLFW;

namespace Super;

/// <summary>
/// Feeds the window's events into the game's input. Only the interactive loop listens. The keys that
/// show and hide the stats panel (<see cref="GameStats.ToggleKey"/>) and, from source, the line about reloads
/// (<see cref="ReloadStatus.ToggleKey"/>) belong to the engine, and the game never sees them.
/// </summary>
internal sealed unsafe class WindowInputFeed
{
    private readonly OsWindow _window;
    private readonly Input _input;
    private readonly GameStats _stats;
    private readonly ReloadStatus _reloads;

    // GLFW keeps only a pointer to each callback, so the delegates live here to stay alive.
    private readonly GlfwCallbacks.KeyCallback _onKey;
    private readonly GlfwCallbacks.MouseButtonCallback _onMouseButton;
    private readonly GlfwCallbacks.CursorPosCallback _onCursorPos;
    private readonly GlfwCallbacks.CursorEnterCallback _onCursorEnter;
    private readonly GlfwCallbacks.ScrollCallback _onScroll;
    private readonly GlfwCallbacks.CharCallback _onChar;
    private readonly GlfwCallbacks.WindowFocusCallback _onFocus;

    public WindowInputFeed(OsWindow window, Input input, GameStats stats, ReloadStatus reloads)
    {
        _window = window;
        _input = input;
        _stats = stats;
        _reloads = reloads;
        _onKey = OnKey;
        _onMouseButton = OnMouseButton;
        _onCursorPos = OnCursorPos;
        _onCursorEnter = OnCursorEnter;
        _onScroll = (_, _, offsetY) => input.Mouse.Feed.Scrolled((float)offsetY);
        _onChar = OnChar;
        // GLFW says a window opened behind another app has focus, so the window's own answer decides.
        _onFocus = (_, _) => PollFocus();
    }

    /// <summary>
    /// Tells the input whether the window has focus. Each frame asks, since a window that opened in the background
    /// gets no focus event when the player clicks into it.
    /// </summary>
    public void PollFocus() => _input.Window.FocusChanged(_window.HasFocus);

    /// <summary>Hands the window's events to the input from now on.</summary>
    public void Listen()
    {
        var glfw = _window.GlfwApi;
        var window = _window.NativeWindow;
        glfw.SetKeyCallback(window, _onKey);
        glfw.SetMouseButtonCallback(window, _onMouseButton);
        glfw.SetCursorPosCallback(window, _onCursorPos);
        glfw.SetCursorEnterCallback(window, _onCursorEnter);
        glfw.SetScrollCallback(window, _onScroll);
        glfw.SetCharCallback(window, _onChar);
        glfw.SetWindowFocusCallback(window, _onFocus);

        // A window that came up behind another, or lost focus before anyone listened, starts out without it.
        PollFocus();
        _input.Keys.Clipboard = new WindowClipboard(_window);

        // GLFW has no touch, so on Windows it's read from the window's own messages. Elsewhere only scripts touch.
        if (OperatingSystem.IsWindows())
        {
            WindowTouch.Attach(_window, _input.Touches.Feed);
        }

        // The cursor may already be over the window, and a first click shouldn't need a move.
        glfw.GetCursorPos(window, out double cursorX, out double cursorY);
        glfw.GetWindowSize(window, out int width, out int height);
        if (cursorX >= 0 && cursorY >= 0 && cursorX < width && cursorY < height)
        {
            _onCursorPos(window, cursorX, cursorY);
        }
    }

    private void OnKey(WindowHandle* window, Silk.NET.GLFW.Keys key, int scanCode, InputAction action, KeyModifiers mods)
    {
        if (!GlfwInput.TryMapKey((int)key, out var mapped))
        {
            return;
        }

        if (action == InputAction.Repeat)
        {
            _input.Keys.Repeated(mapped);
            return;
        }

        bool pressed = action == InputAction.Press;
        if (_stats.TakeKey(mapped, pressed) || _reloads.TakeKey(mapped, pressed))
        {
            return;
        }

        if (pressed)
        {
            _input.KeyDown(mapped);
        }
        else
        {
            _input.KeyUp(mapped);
        }
    }

    private void OnMouseButton(WindowHandle* window, Silk.NET.GLFW.MouseButton button, InputAction action, KeyModifiers mods)
    {
        if ((int)button >= Input.MouseButtonCount)
        {
            return;
        }

        if (action == InputAction.Press)
        {
            _window.FocusOnClick();
            _input.Mouse.Feed.MouseButtonDown((MouseButton)button);
        }
        else if (action == InputAction.Release)
        {
            _input.Mouse.Feed.MouseButtonUp((MouseButton)button);
        }
    }

    private void OnCursorPos(WindowHandle* window, double x, double y)
    {
        var glfw = _window.GlfwApi;
        glfw.GetWindowSize(_window.NativeWindow, out int windowWidth, out int windowHeight);
        _input.Mouse.Feed.MouseMoved(GlfwInput.ToFramebuffer(x, y, (windowWidth, windowHeight), _window.FramebufferSize()));
    }

    private void OnCursorEnter(WindowHandle* window, bool entered)
    {
        if (!entered)
        {
            _input.Mouse.Feed.MouseLeftWindow();
        }
    }

    private void OnChar(WindowHandle* window, uint codepoint)
    {
        foreach (char character in char.ConvertFromUtf32((int)codepoint))
        {
            _input.Keys.Typed(character);
        }
    }
}

/// <summary>The system's clipboard, through the window. GLFW gives back null when it holds no text.</summary>
internal sealed unsafe class WindowClipboard(OsWindow window) : GameClipboard
{
    public override string Text
    {
        get => window.GlfwApi.GetClipboardString(window.NativeWindow) ?? string.Empty;
        set => window.GlfwApi.SetClipboardString(window.NativeWindow, value);
    }
}
