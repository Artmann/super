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

    private Vector2 _minimumPan = new(float.NegativeInfinity);
    private Vector2 _maximumPan = new(float.PositiveInfinity);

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

    /// <summary>
    /// Limits the pan, inclusive, per axis, now and for every later change including the live drag.
    /// Infinity leaves a side open and equal limits pin the axis. Calling it again with the same limits changes nothing.
    /// </summary>
    public void LimitPan(Vector2 minimum, Vector2 maximum)
    {
        CheckLimits(minimum.X, maximum.X);
        CheckLimits(minimum.Y, maximum.Y);
        _minimumPan = minimum;
        _maximumPan = maximum;
        Move(Pan, Zoom);
    }

    private static void CheckLimits(float minimum, float maximum)
    {
        if (float.IsNaN(minimum) || float.IsNaN(maximum))
        {
            throw new ArgumentException("The pan limits can't be NaN.");
        }

        if (minimum > maximum)
        {
            throw new ArgumentException("A minimum pan can't exceed its maximum.");
        }

        if (float.IsPositiveInfinity(minimum) || float.IsNegativeInfinity(maximum))
        {
            throw new ArgumentException("The pan limits must leave a finite pan between them.");
        }
    }

    /// <summary>Sets pan and zoom together. Zoom stays within the configured bounds, and the pan within its limits.</summary>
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

        _view.Value = (Vector2.Clamp(pan, _minimumPan, _maximumPan), Math.Clamp(zoom, MinimumZoom, MaximumZoom));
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
    /// <summary>Called on the next tick when the middle button is pressed and released here without moving far enough to pan.</summary>
    public Action? OnMiddleClick { get; init; }

    /// <summary>
    /// Called on the next tick with the wheel's notches (positive is up or away) turned over the viewport, in place
    /// of zooming the state, for a caller that does its own zoom. With it set, the wheel never changes <see cref="State"/>.
    /// </summary>
    public Action<float>? OnWheel { get; init; }

    public override UiView Body => new PanZoomViewport(Content, State, State.Pan, State.Zoom, OnMiddleClick, OnWheel);
}

internal sealed record PanZoomViewport(UiView Content, PanZoomState State, Vector2 Pan, float Zoom, Action? OnMiddleClick = null, Action<float>? OnWheel = null) : PrimitiveView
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
