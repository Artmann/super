namespace Super.Ui;

public enum Axis
{
    Vertical,
    Horizontal,
}

/// <summary>
/// Shows content too long to fit, moved along one axis. Its children stack along that
/// axis. It fills the room it's offered, clips to it, and shows a scrollbar only when the
/// content overflows. The scrollbar takes its own lane, so it never covers the content.
/// Give <paramref name="Offset"/> to say how far along it is: it goes there when it appears and again whenever the
/// number changes, as far as the content lets it. In between, the wheel and the bar move it as usual.
/// While the content is too short to get there, it goes the rest of the way as the content grows, until it's moved by hand.
/// With <paramref name="Pans"/> the mouse drags it too, as it would a map: the middle button from anywhere inside it,
/// and the left button from where there's nothing to click, slide, carry or type in. A panning scroll view round it moves
/// in the same drag, so one that scrolls down inside one that scrolls across goes both ways.
/// </summary>
public sealed record ScrollView(Axis Axis = Axis.Vertical, float? Offset = null, bool Pans = false) : Container
{
    private bool Vertical => Axis == Axis.Vertical;

    internal override int ChildCount => 1;

    /// <summary>Its one child is a stack of the views it was given.</summary>
    internal override UiView? ChildAt(int index)
    {
        Stack content = Vertical
            ? new VStack(HorizontalAlignment.Leading, 0f)
            : new HStack(VerticalAlignment.Top, 0f);
        for (int i = 0; i < base.ChildCount; i++)
        {
            content.Add(base.ChildAt(i));
        }

        return content;
    }

    internal override UiSize Measure(UiNode node, Proposal proposal)
    {
        float? cross = Vertical ? proposal.Width : proposal.Height;
        float? main = Vertical ? proposal.Height : proposal.Width;
        var content = Measured(node, cross);
        var look = node.Environment.Theme.Scrollbar;
        float mainLength = main is { } offered && !float.IsInfinity(offered) ? offered : Axis.Main(content);
        if (main is { } limit && Axis.Main(content) > limit && cross is { } crossOffer)
        {
            float thickness = look.LaneIn(crossOffer);
            content = Measured(node, Math.Max(crossOffer - thickness, 0f));
            return Axis.SizeOf(mainLength, Math.Min(Axis.Cross(content) + thickness, crossOffer));
        }

        return Axis.SizeOf(mainLength, cross is { } most ? Math.Min(Axis.Cross(content), most) : Axis.Cross(content));
    }

    internal override void Place(UiNode node, UiRect frame)
    {
        float viewport = Vertical ? frame.Height : frame.Width;
        float cross = Vertical ? frame.Width : frame.Height;
        var content = Measured(node, cross);
        bool overflows = Axis.Main(content) > viewport;
        if (overflows)
        {
            content = Measured(node, Math.Max(cross - node.Environment.Theme.Scrollbar.LaneIn(cross), 0f));
        }

        var scroll = node.Scroll;
        scroll.ContentLength = Axis.Main(content);
        scroll.ViewportLength = viewport;
        float? asked = Offset is { } to && float.IsFinite(to) ? to : null;
        if (asked != scroll.Asked)
        {
            scroll.Asked = asked;
            scroll.Pending = asked;
        }

        if (scroll.Pending is { } pending)
        {
            scroll.Offset = pending;
            if (pending <= scroll.MaxScroll)
            {
                scroll.Pending = null;
            }
        }

        scroll.Offset = Math.Clamp(scroll.Offset, 0f, scroll.MaxScroll);
        var inner = node.Children[0]!;
        inner.Place(Vertical
            ? new UiRect(frame.X, frame.Y - scroll.Offset, content.Width, content.Height)
            : new UiRect(frame.X - scroll.Offset, frame.Y, content.Width, content.Height));
    }

    internal override bool Blocks => true;

    internal override UiRect? ClipArea(UiNode node) => node.Frame;

    internal override bool HitsFirst(UiNode node, float x, float y) => BarOf(node).Contains(x, y);

    internal override void Emit(UiNode node, UiDrawList draw) => draw.Nesting.PushClip(node.Frame, 0f);

    /// <summary>The bar comes after the clip ends, so it can't be cut off by what it scrolls.</summary>
    internal override void EmitAfter(UiNode node, UiDrawList draw)
    {
        draw.Nesting.PopClip();
        if (node.Scroll.MaxScroll > 0f)
        {
            node.Environment.Theme.Scrollbar.Draw(draw, BarOf(node), node.Scroll.BarLit);
        }
    }

    /// <summary>This view's bar, where its node was laid out last.</summary>
    internal UiScrollBar BarOf(UiNode node) => new(node.Frame, Vertical, node.Scroll, node.Environment.Theme.Scrollbar);

    /// <summary>The content's size, offered this much room across the axis and as much as it likes along it.</summary>
    private UiSize Measured(UiNode node, float? cross) =>
        node.Children[0]!.Measure(Vertical ? new Proposal(Finite(cross), null) : new Proposal(null, Finite(cross)));

    private static float? Finite(float? length) => length is { } value && float.IsInfinity(value) ? null : length;
}
