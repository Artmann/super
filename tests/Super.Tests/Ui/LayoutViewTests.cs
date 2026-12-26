using Super.Ui;

namespace Super.Tests.Ui;

public sealed class LayoutViewTests
{
    private const float Close = 0.01f;

    /// <summary>A row that starts a new line when the next child doesn't fit, with no gaps.</summary>
    private sealed record WrappingRow : LayoutView
    {
        protected override UiSize Measure(LayoutChildren children, Proposal proposal) => Lines(children, proposal.Width ?? float.PositiveInfinity, default, place: false);

        protected override void Place(LayoutChildren children, UiRect frame) => Lines(children, frame.Width, frame, place: true);

        private static UiSize Lines(LayoutChildren children, float width, UiRect frame, bool place)
        {
            float x = 0f;
            float y = 0f;
            float line = 0f;
            float widest = 0f;
            for (int i = 0; i < children.Count; i++)
            {
                var size = children.Measure(i, new Proposal(null, null));
                if (x > 0f && x + size.Width > width)
                {
                    x = 0f;
                    y += line;
                    line = 0f;
                }

                if (place)
                {
                    children.Place(i, new UiRect(frame.X + x, frame.Y + y, size.Width, size.Height));
                }

                x += size.Width;
                line = Math.Max(line, size.Height);
                widest = Math.Max(widest, x);
            }

            return new UiSize(widest, y + line);
        }
    }

    /// <summary>Asks for a child that isn't there.</summary>
    private sealed record Greedy : LayoutView
    {
        protected override UiSize Measure(LayoutChildren children, Proposal proposal) => children.Measure(children.Count, proposal);

        protected override void Place(LayoutChildren children, UiRect frame)
        {
        }
    }

    private static UiTree Show(UiView view, int width = 800, int height = 600)
    {
        var tree = new UiTree();
        tree.Update(view, width, height);
        return tree;
    }

    private static UiView Corner(UiView view) =>
        view.Frame(maxWidth: UiExtensions.Infinity, maxHeight: UiExtensions.Infinity, alignment: Alignment.TopLeading);

    private static UiView? Nothing => null;

    private static UiView Block(float width, float height, string id) => new Spacer().Frame(width, height).Id(id);

    [Fact]
    public void A_wrapping_row_puts_the_third_child_on_a_second_line()
    {
        var tree = Show(Corner(new WrappingRow { Block(40f, 20f, "a"), Block(40f, 30f, "b"), Block(40f, 20f, "c") }.Id("row").Frame(width: 100f, alignment: Alignment.TopLeading)));

        Assert.Equal(new UiRect(0f, 0f, 40f, 20f), tree.FrameOf("a"));
        Assert.Equal(new UiRect(40f, 0f, 40f, 30f), tree.FrameOf("b"));

        // The first line is as tall as its tallest child, and the third child starts the next.
        Assert.Equal(new UiRect(0f, 30f, 40f, 20f), tree.FrameOf("c"));
        Assert.Equal(new UiSize(80f, 50f), tree.FrameOf("row").Size);
    }

    [Fact]
    public void A_layout_is_as_big_as_its_Measure_says()
    {
        var tree = Show(Corner(new VStack(HorizontalAlignment.Leading, Spacing: 0f)
        {
            new WrappingRow { Block(40f, 20f, "a"), Block(40f, 20f, "b") }.Id("row"),
            Block(10f, 10f, "below"),
        }));

        Assert.Equal(new UiSize(80f, 20f), tree.FrameOf("row").Size);
        Assert.Equal(20f, tree.FrameOf("below").Y, Close);
    }

    [Fact]
    public void Empty_spots_are_not_among_the_children()
    {
        var tree = Show(Corner(new WrappingRow { Nothing, Block(40f, 20f, "a"), Nothing, Block(40f, 20f, "b") }.Id("row")));

        Assert.Equal(new UiRect(0f, 0f, 40f, 20f), tree.FrameOf("a"));
        Assert.Equal(new UiRect(40f, 0f, 40f, 20f), tree.FrameOf("b"));
        Assert.Equal(80f, tree.FrameOf("row").Width, Close);
    }

    [Fact]
    public void Asking_for_a_child_past_the_last_says_how_many_there_are()
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => Show(new Greedy { Block(10f, 10f, "a"), Block(10f, 10f, "b") }));

        Assert.StartsWith("The layout has 2 children, so the index runs from 0 to 1.", error.Message);
    }

    [Fact]
    public void The_rebuilt_ZStack_lays_out_as_before()
    {
        // 200 by 100, with a 40 by 20 child in each of three corners and the middle: the frames a ZStack has always given.
        var tree = Show(Corner(new ZStack(Alignment.BottomTrailing)
        {
            Block(200f, 100f, "back"),
            Nothing,
            Block(40f, 20f, "front"),
        }.Id("stack")));
        var centred = Show(Corner(new ZStack { Block(200f, 100f, "back"), Block(40f, 20f, "front") }));

        Assert.Equal(new UiRect(0f, 0f, 200f, 100f), tree.FrameOf("stack"));
        Assert.Equal(new UiRect(0f, 0f, 200f, 100f), tree.FrameOf("back"));
        Assert.Equal(new UiRect(160f, 80f, 40f, 20f), tree.FrameOf("front"));
        Assert.Equal(new UiRect(80f, 40f, 40f, 20f), centred.FrameOf("front"));
    }
}
