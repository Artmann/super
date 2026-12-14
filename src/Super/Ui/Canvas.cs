using System.Numerics;

namespace Super.Ui;

/// <summary>Draws custom graphics inside its frame. Give it a size with Frame or let its parent stretch it.</summary>
public sealed record Canvas(Action<CanvasDrawing> Draw) : PrimitiveView
{
    /// <summary>Draws again on every update, even one where nothing in the interface changed, for drawing that follows
    /// something outside it, such as a world camera or a live value. Nothing is measured or placed again for it.</summary>
    public bool Redraws { get; init; }

    internal override UiSize Measure(UiNode node, Proposal proposal) =>
        new(Length(proposal.Width), Length(proposal.Height));

    private static float Length(float? value) => value is { } offered && float.IsFinite(offered) ? offered : 10f;

    internal override void Place(UiNode node, UiRect frame)
    {
    }

    internal override void Emit(UiNode node, UiDrawList draw)
    {
        if (Redraws)
        {
            node.Tree.World.Redraws = true;
        }

        draw.Nesting.PushClip(node.Frame, default);
        try
        {
            Draw(new CanvasDrawing(draw, node));
        }
        finally
        {
            draw.Nesting.PopClip();
        }
    }
}

/// <summary>Draws in canvas-local interface units, with the origin at the top left. Use only during the callback.</summary>
public readonly ref struct CanvasDrawing
{
    private readonly UiDrawList _draw;
    private readonly UiNode _node;

    internal CanvasDrawing(UiDrawList draw, UiNode node) => (_draw, _node) = (draw, node);

    /// <summary>The canvas's arranged size.</summary>
    public UiSize Size => _node.Frame.Size;

    /// <summary>Draws a line with round ends.</summary>
    public void Line(Vector2 from, Vector2 to, Color color, float width = 1f)
    {
        if (width > 0f)
        {
            var origin = new Vector2(_node.Frame.X, _node.Frame.Y);
            _draw.AddSegment(from + origin, to + origin, width, color);
        }
    }

    /// <summary>Connects neighbouring points with line segments.</summary>
    public void Polyline(ReadOnlySpan<Vector2> points, Color color, float width = 1f)
    {
        for (int i = 1; i < points.Length; i++)
        {
            Line(points[i - 1], points[i], color, width);
        }
    }

    /// <summary>Fills a rectangle with a colour or gradient.</summary>
    public void Rectangle(UiRect frame, Paint fill) => _draw.AddBox(At(frame), fill, default);

    /// <summary>Fills a circle with a colour or gradient.</summary>
    public void Circle(Vector2 center, float radius, Paint fill) =>
        _draw.AddEllipse(At(new UiRect(center.X - radius, center.Y - radius, 2f * radius, 2f * radius)), fill);

    /// <summary>Stretches an image into the rectangle.</summary>
    public void Image(GameImage source, UiRect frame, Color? tint = null) =>
        _draw.AddImage(At(frame), Vector2.Zero, Vector2.One, tint ?? Color.White, source);

    /// <summary>Draws text using the canvas's inherited font and style.</summary>
    public void Text(string text, UiRect frame, Color? color = null)
    {
        frame = At(frame);
        var style = _node.Environment.Text;
        style = style with { Color = color ?? style.Color, LineLimit = null };
        _draw.AddText(text, frame, style);
        _node.Tree.Atlas.Draw(_draw, text, style, frame);
    }

    private UiRect At(UiRect frame) => frame with { X = frame.X + _node.Frame.X, Y = frame.Y + _node.Frame.Y };
}
