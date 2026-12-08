using System.Numerics;

namespace Super.Ui;

/// <summary>
/// A mouse button dragging the scroll views that pan, so what's under the cursor stays under it. It holds every
/// panning scroll view round the press, so one that scrolls down inside one that scrolls across moves both ways.
/// </summary>
internal sealed class UiScrollPan
{
    private readonly List<Held> _held = [];
    private MouseButton _button;

    public bool Panning => _held.Count > 0;

    /// <summary>Takes hold of the panning scroll views at and above this node. Returns whether there were any.</summary>
    public bool Grab(UiNode? hit, MouseButton button, Vector2 position)
    {
        if (Panning)
        {
            return false;
        }

        for (var node = UiPointerSearch.Find<ScrollView>(hit); node is not null; node = UiPointerSearch.Find<ScrollView>(node.Parent))
        {
            if (node.View is ScrollView { Pans: true })
            {
                _held.Add(new Held(node, node.ToLayout(position), node.Scroll.Offset));
            }
        }

        _button = button;
        return Panning;
    }

    /// <summary>The cursor moved here. Returns whether anything scrolled.</summary>
    public bool Follow(UiTree tree, Vector2 position)
    {
        bool moved = false;
        foreach (var held in _held)
        {
            if (held.Node is { Mounted: true, View: ScrollView view } node)
            {
                var dragged = node.ToLayout(position) - held.DownAt;
                moved |= UiScrolling.ScrollTo(tree, node, held.Offset - (view.Axis == Axis.Horizontal ? dragged.X : dragged.Y));
            }
        }

        return moved;
    }

    /// <summary>The button that pans let go. Returns whether it was panning.</summary>
    public bool Release(MouseButton button)
    {
        if (!Panning || button != _button)
        {
            return false;
        }

        _held.Clear();
        return true;
    }

    /// <summary>Lets go of what left the tree.</summary>
    public void ForgetUnmounted() => _held.RemoveAll(held => !held.Node.Mounted);

    /// <summary>A scroll view, where the cursor was in it at the press, and how far along it was then.</summary>
    private readonly record struct Held(UiNode Node, Vector2 DownAt, float Offset);
}
