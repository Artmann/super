using System.Numerics;

namespace Super.Ui;

/// <summary>The pan and zoom of a viewport, in interface units. Keep this alongside the diagram's state.</summary>
public sealed class PanZoomState
{
    private readonly State<(Vector2 Pan, float Zoom)> _view = new((Vector2.Zero, 1f));

    public PanZoomState(float minimumZoom = 0.25f, float maximumZoom = 4f)
    {
        if (!float.IsFinite(minimumZoom) || minimumZoom <= 0f || minimumZoom > 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(minimumZoom));
        }

        if (!float.IsFinite(maximumZoom) || maximumZoom < 1f)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumZoom));
        }

        MinimumZoom = minimumZoom;
        MaximumZoom = maximumZoom;
    }

    public float MinimumZoom { get; }
    public float MaximumZoom { get; }

    /// <summary>The offset from the viewport's top-left corner, in viewport units.</summary>
    public Vector2 Pan
    {
        get => _view.Value.Pan;
        set => Move(value, Zoom);
    }

    public float Zoom
    {
        get => _view.Value.Zoom;
        set => Move(Pan, value);
    }

    /// <summary>Sets pan and zoom together. Zoom stays within the configured bounds.</summary>
    public void Move(Vector2 pan, float zoom)
    {
        if (!float.IsFinite(pan.X) || !float.IsFinite(pan.Y))
        {
            throw new ArgumentOutOfRangeException(nameof(pan));
        }

        if (!float.IsFinite(zoom))
        {
            throw new ArgumentOutOfRangeException(nameof(zoom));
        }

        _view.Value = (pan, Math.Clamp(zoom, MinimumZoom, MaximumZoom));
    }

    internal void ZoomAt(Vector2 point, float notches)
    {
        var (pan, zoom) = _view.Value;
        float next = Math.Clamp(zoom * MathF.Pow(1.2f, notches), MinimumZoom, MaximumZoom);
        Move(point - (point - pan) * (next / zoom), next);
    }
}

/// <summary>A clipped viewport that pans with middle-button dragging and zooms around the mouse wheel.</summary>
public sealed record PanZoom(UiView Content, PanZoomState State) : UiView
{
    public override UiView Body => new PanZoomViewport(Content, State, State.Pan, State.Zoom);
}

internal sealed record PanZoomViewport(UiView Content, PanZoomState State, Vector2 Pan, float Zoom) : PrimitiveView
{
    internal override int ChildCount => 1;
    internal override UiView? ChildAt(int index) => Content;
    internal override bool Blocks => true;
    internal override UiRect? ClipArea(UiNode node) => node.Frame;

    internal override UiSize Measure(UiNode node, Proposal proposal)
    {
        var natural = node.Children[0]!.Measure(default);
        return new UiSize(ViewportLength(proposal.Width, natural.Width), ViewportLength(proposal.Height, natural.Height));
    }

    private static float ViewportLength(float? asked, float natural) =>
        asked is { } length && float.IsFinite(length) ? length : natural;

    internal override void Place(UiNode node, UiRect frame)
    {
        var child = node.Children[0]!;
        var size = child.Measure(default);
        child.Place(new UiRect(frame.X, frame.Y, size.Width, size.Height));
    }

    internal override void Emit(UiNode node, UiDrawList draw)
    {
        draw.Nesting.PushClip(node.Frame, default);
        draw.Nesting.PushTransform(Origin(node.Frame), Zoom, Pan);
    }

    internal override void EmitAfter(UiNode node, UiDrawList draw)
    {
        draw.Nesting.PopScale();
        draw.Nesting.PopClip();
    }

    public Vector2 Inverse(UiRect frame, Vector2 point)
    {
        var origin = Origin(frame);
        return origin + (point - origin - Pan) / Zoom;
    }

    public UiRect Forward(UiRect frame, UiRect rect)
    {
        var origin = Origin(frame);
        var at = origin + Pan + (Origin(rect) - origin) * Zoom;
        return new UiRect(at.X, at.Y, rect.Width * Zoom, rect.Height * Zoom);
    }

    public static Vector2 Origin(UiRect rect) => new(rect.X, rect.Y);
}
