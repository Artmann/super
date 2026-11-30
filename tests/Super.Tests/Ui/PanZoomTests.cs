using System.Numerics;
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
}
