using System.Numerics;
using Super.Ui;

namespace Super.Tests.Ui;

/// <summary>A canvas that redraws follows what's outside the interface without laying anything out again.</summary>
public sealed class CanvasRedrawTests
{
    private sealed class Counts
    {
        public int Measures { get; set; }

        public int Places { get; set; }

        public int Draws { get; set; }

        public string Label { get; set; } = "a";
    }

    // Counts how often the tree measures it, which it does only when it lays out.
    private sealed record Probe(Counts Counts) : PrimitiveView
    {
        internal override UiSize Measure(UiNode node, Proposal proposal)
        {
            Counts.Measures++;
            return new UiSize(10f, 10f);
        }

        internal override void Place(UiNode node, UiRect frame)
        {
            Counts.Places++;
        }
    }

    private static UiView Screen(Counts counts, Action<CanvasDrawing> draw, bool redraws) =>
        new VStack { new Probe(counts), new Canvas(draw) { Redraws = redraws }.Frame(100f, 50f) };

    private static Action<CanvasDrawing> Drawer(Counts counts) => draw =>
    {
        counts.Draws++;
        draw.Text(counts.Label, new UiRect(0f, 0f, 50f, 20f));
    };

    [Fact]
    public void A_redrawing_canvas_draws_on_every_update_without_laying_out()
    {
        var counts = new Counts();
        var view = Screen(counts, Drawer(counts), redraws: true);
        var tree = new UiTree();

        tree.Update(view, 800, 600);
        int measured = counts.Measures;
        int placed = counts.Places;
        for (int i = 1; i < 4; i++)
        {
            tree.Update(view, 800, 600);
        }

        Assert.Equal(4, counts.Draws);
        Assert.Equal(measured, counts.Measures);
        Assert.Equal(placed, counts.Places);
    }

    [Fact]
    public void A_canvas_that_does_not_redraw_draws_once_for_the_same_delegate()
    {
        var counts = new Counts();
        var view = Screen(counts, Drawer(counts), redraws: false);
        var tree = new UiTree();

        tree.Update(view, 800, 600);
        int measured = counts.Measures;
        int placed = counts.Places;
        for (int i = 1; i < 4; i++)
        {
            tree.Update(view, 800, 600);
        }

        Assert.Equal(1, counts.Draws);
        Assert.Equal(measured, counts.Measures);
        Assert.Equal(placed, counts.Places);
    }

    [Fact]
    public void What_a_redrawing_canvas_draws_later_shows_up_in_place()
    {
        var counts = new Counts();
        var view = Screen(counts, Drawer(counts), redraws: true);
        var tree = new UiTree();
        tree.Update(view, 800, 600);
        var first = Assert.Single(tree.ShownText);
        int measured = counts.Measures;
        int placed = counts.Places;

        counts.Label = "b";
        tree.Update(view, 800, 600);

        var second = Assert.Single(tree.ShownText);
        Assert.Equal("b", second.Text);
        Assert.Equal(first.Frame, second.Frame);
        Assert.Equal(measured, counts.Measures);
        Assert.Equal(placed, counts.Places);
    }

    [Fact]
    public void An_open_popup_stays_while_a_canvas_redraws()
    {
        var counts = new Counts();
        UiView view = new VStack
        {
            new Text("trigger").Popover(true, () => { }, new Text("choice")),
            new Canvas(Drawer(counts)) { Redraws = true }.Frame(100f, 50f),
        };
        var tree = new UiTree();
        // Long enough for the popup's entrance to end, after which nothing but the canvas asks for a draw.
        for (int i = 0; i < 60; i++)
        {
            tree.Update(view, 800, 600);
            Assert.Contains(tree.ShownText, text => text.Text == "choice");
            Assert.NotNull(tree.Layers.Trapping);
        }

        Assert.Equal(60, counts.Draws);
    }

    [Fact]
    public void A_view_over_the_world_and_a_blur_still_count_after_a_canvas_redraws()
    {
        var counts = new Counts();
        UiView view = new VStack
        {
            new Text("name").AtWorld(Vector3.Zero),
            new BlurModifier(new Text("cover"), 0.5f),
            new Canvas(Drawer(counts)) { Redraws = true }.Frame(100f, 50f),
        };
        var tree = new UiTree();

        tree.Update(view, 800, 600);
        tree.Update(view, 800, 600);

        Assert.Equal(2, counts.Draws);
        Assert.Equal(1, tree.World.Anchored);
        Assert.Equal(0.5f, tree.World.Blur);
    }

    [Fact]
    public void A_tooltip_leaves_no_popup_blur_or_world_view_behind()
    {
        var counts = new Counts();
        var view = Screen(counts, Drawer(counts), redraws: true);
        UiView tooltip = new VStack
        {
            new Text("tip").Popover(true, () => { }, new Text("choice")),
            new Text("name").AtWorld(Vector3.Zero),
            new BlurModifier(new Text("cover"), 0.5f),
        };
        var tree = new UiTree();
        tree.Update(view, 800, 600);

        tree.ShowOverlays(null, tooltip, Vector2.Zero);
        Assert.Contains(tree.ShownText, text => text.Text == "tip");
        tree.Update(view, 800, 600);
        tree.ShowOverlays(null, null, Vector2.Zero);

        Assert.Null(tree.Layers.Trapping);
        Assert.Equal(0, tree.World.Anchored);
        Assert.Equal(0f, tree.World.Blur);
    }
}
