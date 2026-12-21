using System.Numerics;
using Super.Testing;
using Super.Ui;

namespace Super.Tests.Ui;

public sealed class PanZoomTests
{
    [Fact]
    public void A_button_can_be_clicked_after_dragging_and_wheel_zooming()
    {
        var state = new PanZoomState();
        using var run = PointerGame.Show(game => new PanZoom(
            new Button("Node", () => game.Log.Add("clicked")).Frame(80f, 40f).Id("node"), state)
            .Frame(400f, 300f)
            .Frame(maxWidth: UiExtensions.Infinity, maxHeight: UiExtensions.Infinity, alignment: Alignment.TopLeading));

        run.Input.MoveMouse(new Vector2(200f, 160f));
        run.Input.Hold(MouseButton.Middle);
        run.Input.MoveMouse(new Vector2(300f, 220f));
        run.Input.Release(MouseButton.Middle);
        run.Ticks(2);
        Assert.Equal(new Vector2(100f, 60f), state.Pan);

        run.Input.MoveMouse(new Vector2(120f, 70f));
        run.Input.Scroll(1f);
        run.Ticks(2);
        Assert.Equal(1.2f, state.Zoom, 4);
        Assert.Equal(96f, run.FrameOf("node").X, 3);
        Assert.Equal(58f, run.FrameOf("node").Y, 3);

        PointerGame.Click(run, new Vector2(150f, 80f));
        Assert.Equal(["clicked"], run.Game.Log);
        PointerGame.Click(run, new Vector2(40f, 20f));
        Assert.Equal(["clicked"], run.Game.Log);
    }

    private static HeadlessRun<PointerGame> ShowLimited(PanZoomState state, List<string> clicks) => PointerGame.Show(game => new PanZoom(
        new Button("Node", () => game.Log.Add("clicked")).Frame(80f, 40f).Id("node"), state)
    {
        OnMiddleClick = () => clicks.Add("middle"),
    }
        .Frame(400f, 300f)
        .Frame(maxWidth: UiExtensions.Infinity, maxHeight: UiExtensions.Infinity, alignment: Alignment.TopLeading));

    [Fact]
    public void Pan_limits_hold_live_during_a_middle_drag()
    {
        var state = new PanZoomState();
        state.LimitPan(new Vector2(-50f, -50f), new Vector2(50f, 50f));
        using var run = ShowLimited(state, []);

        run.Input.MoveMouse(new Vector2(200f, 160f));
        run.Input.Hold(MouseButton.Middle);
        run.Input.MoveMouse(new Vector2(400f, 300f));
        run.Ticks(1);

        Assert.Equal(new Vector2(50f, 50f), state.Pan);

        run.Input.MoveMouse(new Vector2(380f, 290f));
        run.Ticks(1);
        Assert.Equal(new Vector2(30f, 40f), state.Pan);
    }

    [Fact]
    public void Equal_limits_hold_an_axis_still()
    {
        var state = new PanZoomState();
        state.LimitPan(new Vector2(0f, float.NegativeInfinity), new Vector2(0f, float.PositiveInfinity));
        using var run = ShowLimited(state, []);

        run.Input.MoveMouse(new Vector2(200f, 160f));
        run.Input.Hold(MouseButton.Middle);
        run.Input.MoveMouse(new Vector2(300f, 220f));
        run.Ticks(1);

        Assert.Equal(new Vector2(0f, 60f), state.Pan);
    }

    [Fact]
    public void Limiting_the_pan_clamps_the_current_pan_and_later_changes()
    {
        var state = new PanZoomState { Pan = new Vector2(100f, -100f) };

        state.LimitPan(new Vector2(-10f, -10f), new Vector2(10f, 10f));
        Assert.Equal(new Vector2(10f, -10f), state.Pan);

        state.Pan = new Vector2(-99f, 99f);
        Assert.Equal(new Vector2(-10f, 10f), state.Pan);

        state.Move(new Vector2(50f, 50f), 2f);
        Assert.Equal(new Vector2(10f, 10f), state.Pan);
    }

    [Fact]
    public void Bad_pan_limits_throw()
    {
        var state = new PanZoomState();

        Assert.Throws<ArgumentException>(() => state.LimitPan(new Vector2(float.NaN, 0f), Vector2.Zero));
        Assert.Throws<ArgumentException>(() => state.LimitPan(Vector2.Zero, new Vector2(0f, float.NaN)));
        Assert.Throws<ArgumentException>(() => state.LimitPan(new Vector2(1f, 0f), new Vector2(0f, 0f)));
        Assert.Throws<ArgumentException>(() => state.LimitPan(new Vector2(0f, 1f), new Vector2(0f, 0f)));
        Assert.Throws<ArgumentException>(() => state.LimitPan(new Vector2(float.PositiveInfinity, 0f), new Vector2(float.PositiveInfinity, 0f)));
        Assert.Throws<ArgumentException>(() => state.LimitPan(new Vector2(0f, float.NegativeInfinity), new Vector2(0f, float.NegativeInfinity)));
    }

    [Fact]
    public void A_middle_click_calls_back_once_and_moves_nothing()
    {
        var clicks = new List<string>();
        var state = new PanZoomState();
        using var run = ShowLimited(state, clicks);

        run.Input.MoveMouse(new Vector2(200f, 160f));
        run.Input.Hold(MouseButton.Middle);
        run.Input.MoveMouse(new Vector2(202f, 161f));
        run.Input.Release(MouseButton.Middle);
        run.Ticks(3);

        Assert.Equal(["middle"], clicks);
        Assert.Equal(Vector2.Zero, state.Pan);
    }

    [Fact]
    public void A_middle_drag_does_not_call_back_even_when_it_returns_to_the_start()
    {
        var clicks = new List<string>();
        using var run = ShowLimited(new PanZoomState(), clicks);

        run.Input.MoveMouse(new Vector2(200f, 160f));
        run.Input.Hold(MouseButton.Middle);
        run.Input.MoveMouse(new Vector2(260f, 160f));
        run.Input.MoveMouse(new Vector2(200f, 160f));
        run.Input.Release(MouseButton.Middle);
        run.Ticks(3);

        Assert.Empty(clicks);
    }

    [Fact]
    public void A_middle_drag_catches_up_with_the_cursor_once_it_pans()
    {
        var state = new PanZoomState();
        using var run = ShowLimited(state, []);

        run.Input.MoveMouse(new Vector2(200f, 160f));
        run.Input.Hold(MouseButton.Middle);
        run.Input.MoveMouse(new Vector2(202f, 160f));
        run.Input.MoveMouse(new Vector2(210f, 160f));
        run.Ticks(1);

        Assert.Equal(new Vector2(10f, 0f), state.Pan);
    }

    [Theory]
    [InlineData(false, 1f, new[] { "middle", "wheel" })]
    [InlineData(true, 1f, new string[0])]
    [InlineData(false, 0f, new[] { "middle" })]
    public void The_callbacks_stay_quiet_when_disabled_and_for_a_sideways_scroll(bool disabled, float notches, string[] expected)
    {
        var log = new List<string>();
        using var run = PointerGame.Show(game => new PanZoom(new Text("node").Frame(80f, 40f), new PanZoomState())
        {
            OnMiddleClick = () => log.Add("middle"),
            OnWheel = _ => log.Add("wheel"),
        }
            .Frame(400f, 300f)
            .Disabled(disabled)
            .Frame(maxWidth: UiExtensions.Infinity, maxHeight: UiExtensions.Infinity, alignment: Alignment.TopLeading));

        run.Input.MoveMouse(new Vector2(120f, 70f));
        run.Input.Hold(MouseButton.Middle);
        run.Input.Release(MouseButton.Middle);
        run.Input.Scroll(notches);
        run.Ticks(2);

        Assert.Equal(expected, log);
    }

    [Fact]
    public void The_wheel_goes_to_on_wheel_and_leaves_the_zoom_and_pan_alone()
    {
        var state = new PanZoomState();
        var wheel = new List<float>();
        using var run = PointerGame.Show(game => new PanZoom(new Text("node").Frame(80f, 40f), state)
        {
            OnWheel = notches => wheel.Add(notches),
        }
            .Frame(400f, 300f)
            .Frame(maxWidth: UiExtensions.Infinity, maxHeight: UiExtensions.Infinity, alignment: Alignment.TopLeading));
        float zoom = state.Zoom;
        var pan = state.Pan;

        run.Input.MoveMouse(new Vector2(120f, 70f));
        run.Input.Scroll(1f);
        run.Ticks(2);

        Assert.Equal([1f], wheel);
        Assert.Equal(zoom, state.Zoom);
        Assert.Equal(pan, state.Pan);
    }
}
