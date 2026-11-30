using System.Numerics;

namespace Super.Ui;

/// <summary>Draws and clips the visible rows of a multiline text field.</summary>
internal sealed record MultilineInputView(string Text, string Prompt, int Rows, UiTextEdit Edit, bool Focused) : PrimitiveView
{
    private const float CaretWidth = 1.5f;

    internal override IReadOnlyList<UiView?> Children => [];
    internal override bool Blocks => true;

    internal override UiSize Measure(UiNode node, Proposal proposal) => new(
        proposal.Width ?? 240f, node.Tree.Atlas.Measure("Ag", node.Environment.Text, null).Height * Rows);

    internal override void Place(UiNode node, UiRect frame)
    {
    }

    internal override void Emit(UiNode node, UiDrawList draw)
    {
        var frame = node.Frame;
        string text = Text.Length > 0 ? Text : Prompt;
        var style = Style(node);
        var colors = node.Environment.Theme.Colors;
        var layout = Layout(node, Text);
        int row = layout.Row(Edit.Caret);
        float offset = Scroll(node, layout, row);
        var content = frame with { Y = frame.Y - offset, Width = WrapWidth(frame), Height = layout.Count * layout.LineHeight };

        draw.Nesting.PushClip(frame, default);
        if (Focused && Edit.HasSelection)
        {
            Highlight(draw, content, layout, colors.Primary with { A = 0.35f });
        }

        if (Text.Length == 0)
        {
            style = style with { Color = colors.MutedForeground };
        }

        draw.AddText(text, content, style);
        node.Tree.Atlas.Draw(draw, text, style, content);
        if (Focused)
        {
            draw.AddBox(new UiRect(content.X + layout.X(row, Edit.Caret), content.Y + row * layout.LineHeight,
                CaretWidth, layout.LineHeight), Style(node).Color, default);
        }

        draw.Nesting.PopClip();
    }

    private void Highlight(UiDrawList draw, UiRect content, UiTextLayout layout, Color color)
    {
        int from = layout.Row(Edit.SelectionStart);
        int to = layout.Row(Edit.SelectionEnd);
        for (int row = from; row <= to; row++)
        {
            int start = row == from ? Edit.SelectionStart : layout.Edge(row, end: false);
            int end = row == to ? Edit.SelectionEnd : layout.Edge(row, end: true);
            float x = layout.X(row, start);
            float width = layout.X(row, end) - x + (row < to ? CaretWidth : 0f);
            draw.AddBox(new UiRect(content.X + x, content.Y + row * layout.LineHeight, width, layout.LineHeight), color, default);
        }
    }

    public int IndexAt(UiNode node, Vector2 position) =>
        Layout(node, Text).Index(position - new Vector2(node.Frame.X, node.Frame.Y - node.Scroll.Offset));

    public static UiTextLayout Layout(UiNode node, string text) =>
        new(node.Tree.Atlas, text, Style(node), WrapWidth(node.Frame));

    private static float WrapWidth(UiRect frame) => Math.Max(0f, frame.Width - CaretWidth);

    private static TextLook Style(UiNode node) => node.Environment.Text with { Alignment = TextAlignment.Leading, LineLimit = null };

    private float Scroll(UiNode node, UiTextLayout layout, int row)
    {
        float top = row * layout.LineHeight;
        var scroll = node.Scroll;
        float maximum = Math.Max(0f, layout.Count * layout.LineHeight - node.Frame.Height);
        if (Focused)
        {
            scroll.Offset = Math.Clamp(scroll.Offset, Math.Min(top + layout.LineHeight - node.Frame.Height, top), top);
        }

        return scroll.Offset = Math.Clamp(scroll.Offset, 0f, maximum);
    }
}
