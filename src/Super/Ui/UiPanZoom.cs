using System.Numerics;

namespace Super.Ui;

/// <summary>Pointer movement consumed by the nearest pan-and-zoom viewport.</summary>
internal sealed class UiPanZoom
{
    private UiNode? _held;
    private Vector2 _last;
    private Vector2 _down;
    private bool _moved;

    /// <summary>Takes a middle press over a viewport. Returns whether it did.</summary>
    public bool Grab(MouseButton button, UiNode hit, Vector2 position)
    {
        if (button != MouseButton.Middle)
        {
            return false;
        }

        _held = UiPointerSearch.Find<PanZoomViewport>(hit);
        _last = position;
        _down = position;
        _moved = false;
        return _held is not null;
    }

    public bool Follow(Vector2 position)
    {
        if (_held is not { Mounted: true, View: PanZoomViewport viewport } node)
        {
            return false;
        }

        _moved |= Vector2.Distance(position, _down) >= UiGestures.DragThreshold;
        // A press that may still be a click moves nothing. Once it's a pan, it catches up with the cursor.
        if (!_moved && viewport.OnMiddleClick is not null)
        {
            return true;
        }

        viewport.State.Pan += node.ToLayout(position) - node.ToLayout(_last);
        _last = position;
        return true;
    }

    /// <summary>Lets go. A press that never moved far is a click, which waits for the tick.</summary>
    public bool Release(MouseButton button, out Action? click)
    {
        click = null;
        if (button != MouseButton.Middle)
        {
            return false;
        }

        click = _held is { Mounted: true, Environment.Disabled: false, View: PanZoomViewport { OnMiddleClick: { } onClick } } && !_moved ? onClick : null;
        bool held = _held is not null;
        _held = null;
        return held;
    }

    /// <summary>Zooms the viewport under the wheel, or with <see cref="PanZoom.OnWheel"/> set, hands the notches to it on the tick.</summary>
    public static bool Wheel(UiNode hit, Vector2 position, float notches, out Action? callback)
    {
        callback = null;
        if (UiPointerSearch.Find<PanZoomViewport>(hit) is not { View: PanZoomViewport viewport } node)
        {
            return false;
        }

        if (viewport.OnWheel is { } onWheel)
        {
            callback = node.Environment.Disabled ? null : () => onWheel(notches);
            return true;
        }

        viewport.State.ZoomAt(node.ToLayout(position) - PanZoomViewport.Origin(node.Frame), notches);
        return true;
    }
}

internal static class PanZoomCoordinates
{
    internal static Vector2 ToLayout(this UiNode node, Vector2 screen)
    {
        if (UiPointerSearch.Up(node) is not { } parent)
        {
            return screen;
        }

        var point = parent.ToLayout(screen);
        return parent.View is PanZoomViewport viewport ? viewport.Inverse(parent.Frame, point) : point;
    }

    internal static UiRect ToScreen(this UiNode child, UiRect area)
    {
        for (var node = UiPointerSearch.Up(child); node is not null; node = UiPointerSearch.Up(node))
        {
            if (node.View is PanZoomViewport viewport)
            {
                area = viewport.Forward(node.Frame, area).Intersect(node.Frame);
            }
        }

        return area;
    }
}
