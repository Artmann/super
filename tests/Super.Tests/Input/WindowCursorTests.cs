using Silk.NET.GLFW;

namespace Super.Tests;

public class WindowCursorTests
{
    [Fact]
    public void A_locked_mouse_locks_the_cursor_while_the_window_has_focus()
    {
        var input = new Input();
        input.Mouse.Locked = true;

        Assert.Equal(CursorModeValue.CursorDisabled, WindowCursor.ModeFor(input.Mouse, focused: true));
    }

    [Fact]
    public void A_locked_mouse_leaves_the_cursor_free_while_the_window_is_in_the_background()
    {
        var input = new Input();
        input.Mouse.Locked = true;

        Assert.Equal(CursorModeValue.CursorNormal, WindowCursor.ModeFor(input.Mouse, focused: false));
    }

    [Fact]
    public void A_hidden_cursor_stays_hidden_in_the_background_since_it_holds_nothing()
    {
        var input = new Input();
        input.Mouse.HideCursor = true;

        Assert.Equal(CursorModeValue.CursorHidden, WindowCursor.ModeFor(input.Mouse, focused: false));
    }
}
