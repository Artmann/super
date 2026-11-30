using System.Numerics;

namespace Super.Ui;

/// <summary>Pointer movement consumed by the nearest pan-and-zoom viewport.</summary>
internal sealed class UiPanZoom
{
    private UiNode? _held;
    private Vector2 _last;

    public bool Grab(UiNode? hit, Vector2 position)
    {
        _held = UiPointerSearch.Find<PanZoomViewport>(hit);
        _last = position;
        return _held is not null;
    }

    public bool Follow(Vector2 position)
    {
        if (_held is not { Mounted: true, View: PanZoomViewport viewport } node)
        {
            return false;
        }

        viewport.State.Pan += node.ToLayout(position) - node.ToLayout(_last);
        _last = position;
        return true;
    }

    public bool Release()
    {
        bool held = _held is not null;
        _held = null;
        return held;
    }

    public static bool Wheel(UiNode hit, Vector2 position, float notches)
    {
        if (UiPointerSearch.Find<PanZoomViewport>(hit) is not { View: PanZoomViewport viewport } node)
        {
            return false;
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
