using System.Numerics;

namespace Super.Ui;

/// <summary>
/// The window a multiline text field shows its text through, as tall as its rows and the space above and below them.
/// It scrolls when the text is taller, and brings the caret into view when the player moves it, so the wheel and the
/// bar can still look elsewhere in between.
/// </summary>
internal sealed record MultilineViewport(MultilineInputView Input, int Rows, float Side, float Above)
    : Modifier(new ScrollView { Input.Padding(Side, Above) })
{
    internal override UiSize Measure(UiNode node, Proposal proposal)
    {
        float line = node.Tree.Atlas.Measure("Ag", node.Environment.Text, null).Height;
        return new UiSize(proposal.Width ?? 240f, line * Rows + Above * 2f);
    }

    internal override void Place(UiNode node, UiRect frame)
    {
        Inner(node).Place(frame);
        (string, int)? caret = Input.Focused ? (Input.Text, Input.Edit.Caret) : null;
        if (caret == node.Scroll.Followed)
        {
            return;
        }

        node.Scroll.Followed = caret;
        if (caret is not null && UiFocusStops.Below<MultilineInputView>(node) is { } text)
        {
            var layout = MultilineInputView.Layout(text, Input.Text);
            float top = text.Frame.Y + layout.Row(Input.Edit.Caret) * layout.LineHeight - Above;
            float bottom = top + layout.LineHeight + Above * 2f;
            var scroll = Inner(node).Scroll;
            scroll.Offset += top < frame.Y ? top - frame.Y : Math.Max(bottom - frame.Bottom, 0f);
            Inner(node).Place(frame);
        }
    }
}

/// <summary>Draws all rows of a multiline text field, which a <see cref="MultilineViewport"/> scrolls and clips.</summary>
internal sealed record MultilineInputView(string Text, string Prompt, UiTextEdit Edit, bool Focused) : PrimitiveView
{
    internal override bool Blocks => true;

    internal override UiSize Measure(UiNode node, Proposal proposal)
    {
        float width = proposal.Width ?? 240f;
        var layout = new UiTextLayout(node.Tree.Atlas, Text.Length > 0 ? Text : Prompt, Style(node), WrapWidth(node, width));
        return new UiSize(width, layout.Count * layout.LineHeight);
    }

    internal override void Place(UiNode node, UiRect frame)
    {
    }

    internal override void Emit(UiNode node, UiDrawList draw)
    {
        var frame = node.Frame;
        string text = Text.Length > 0 ? Text : Prompt;
        var style = Style(node);
        var colors = node.Environment.Theme.Colors;
        var caret = node.Environment.Theme.Caret;
        var layout = Layout(node, Text);
        int row = layout.Row(Edit.Caret);
        var content = frame with { Width = WrapWidth(node, frame.Width) };

        if (Focused && Edit.HasSelection)
        {
            Highlight(draw, content, layout, colors.Primary with { A = 0.35f }, caret.Room);
        }

        if (Text.Length == 0)
        {
            style = style with { Color = colors.MutedForeground };
        }

        // The caret stands before the prompt, not over its first letter.
        var at = Text.Length > 0 ? content : frame with { X = frame.X + caret.PromptInset, Width = Math.Max(0f, frame.Width - caret.PromptInset) };
        draw.AddText(text, at, style);
        node.Tree.Atlas.Draw(draw, text, style, at);
        if (Focused)
        {
            caret.Draw(draw, content.X + layout.X(row, Edit.Caret), content.Y + row * layout.LineHeight, layout.LineHeight,
                Style(node).Color);
        }
    }

    private void Highlight(UiDrawList draw, UiRect content, UiTextLayout layout, Color color, float caret)
    {
        int from = layout.Row(Edit.SelectionStart);
        int to = layout.Row(Edit.SelectionEnd);
        for (int row = from; row <= to; row++)
        {
            int start = row == from ? Edit.SelectionStart : layout.Edge(row, end: false);
            int end = row == to ? Edit.SelectionEnd : layout.Edge(row, end: true);
            float x = layout.X(row, start);
            float width = layout.X(row, end) - x + (row < to ? caret : 0f);
            draw.AddBox(new UiRect(content.X + x, content.Y + row * layout.LineHeight, width, layout.LineHeight), color, default);
        }
    }

    public int IndexAt(UiNode node, Vector2 position) =>
        Layout(node, Text).Index(position - new Vector2(node.Frame.X, node.Frame.Y));

    public static UiTextLayout Layout(UiNode node, string text) =>
        new(node.Tree.Atlas, text, Style(node), WrapWidth(node, node.Frame.Width));

    private static float WrapWidth(UiNode node, float width) => Math.Max(0f, width - node.Environment.Theme.Caret.Room);

    private static TextLook Style(UiNode node) => node.Environment.Text with { Alignment = TextAlignment.Leading, LineLimit = null };
}
