namespace Super.Ui;

/// <summary>
/// A line of text the player types into, such as a name or a chat message. It shows <paramref name="Text"/>,
/// or <paramref name="Prompt"/> in a muted colour while that's empty, and calls <paramref name="OnChange"/>
/// with the new text on the next tick after each edit, which the game keeps and passes back. A click or Tab
/// focuses it; then it takes typing, the arrows with Shift and Ctrl, Home and End, Backspace and Delete,
/// Ctrl+A, C, X and V, and Enter, which calls <see cref="OnSubmit"/>. Escape lets go. It fills the width it's
/// offered, and the prompt names it for tests.
/// </summary>
public sealed record TextField(string Prompt, string Text, Action<string>? OnChange = null, bool Disabled = false) : UiView
{
    /// <summary>What Enter does in a single-line field, with the text as it is.</summary>
    public Action<string>? OnSubmit { get; init; }

    /// <summary>How many rows to show. Two or more allows editing multiple lines, and text with more rows scrolls.</summary>
    public int Lines { get; init; } = 1;

    /// <summary>
    /// Whether the keys pressed while it has focus reach the game too, for a console that completes on Tab or steps
    /// through its history with the arrows. The field uses them all the same, except that Up and Down stay in a
    /// single-line field instead of moving focus. Off, the default, a focused field keeps its keys from the game.
    /// </summary>
    public bool SharesKeys { get; init; }

    /// <summary>
    /// Whether Escape empties the field and keeps focus while it has text, for a search box. Escape in an empty field
    /// still lets go.
    /// </summary>
    public bool ClearsOnEscape { get; init; }

    /// <summary>
    /// Whether all of the text is selected when the field takes focus, by a click, Tab or any other way, so that what's
    /// typed next takes its place, as in a form of numbers. A click in the field once it has focus puts the caret there.
    /// </summary>
    public bool SelectsOnFocus { get; init; }

    /// <summary>
    /// What the field makes of its text after each edit, such as only its digits or its first ten characters. It runs
    /// before the text shows, so what it takes out is never seen, and <see cref="OnChange"/> gets the text it returns. An
    /// edit it undoes, such as a letter typed in a field of digits, changes nothing. Text the game passes in isn't filtered.
    /// </summary>
    public Func<string, string>? Filter { get; init; }

    /// <summary>Whether it shows dots instead of the text and won't copy it, for a <see cref="SecureField"/>.</summary>
    internal bool Secure { get; init; }

    /// <summary>Whether it's a <see cref="SearchField"/>, with a magnifying glass and a button that empties it.</summary>
    internal bool Searches { get; init; }

    public override UiView Body
    {
        get
        {
            var environment = Environment;
            var theme = environment.Theme;
            var metrics = environment.Metrics;
            bool off = Disabled || environment.Disabled;
            var focused = UseState(false);
            var input = new UiTextInput(UseState(default(TextFieldMemory)), this);
            var edit = input.Edit;
            string shown = Secure ? new string('•', edit.Text.Length) : edit.Text;
            bool active = focused.Value && !off;
            float side = MathF.Round(metrics.Padding * 0.75f);

            // The space above the first of several lines is about what a single line has, and scrolls with the text.
            PrimitiveView inner = input.Multiline
                ? new MultilineViewport(new MultilineInputView(shown, Prompt, edit, active), Lines, side, MathF.Round(Math.Max(metrics.Height - metrics.FontSize, 0f) / 2f))
                : new TextInputView(shown, Prompt, edit.Caret, edit.Anchor, active);
            UiView content = inner.FontSize(metrics.FontSize);
            if (Searches)
            {
                content = SearchRow(content, edit.Text.Length > 0 && !off, theme, metrics);
            }

            var box = content
                .Padding(input.Multiline ? 0f : side, 0f)
                .Frame(maxWidth: UiExtensions.Infinity, minHeight: metrics.Height, alignment: Alignment.Leading)
                .Background(theme.Colors.Input with { A = theme.Colors.Input.A * 0.2f })
                .Border(1f, theme.Colors.Input)
                .CornerRadius(theme.Radius)
                .Opacity(off ? 0.5f : 1f);
            var meaning = new SemanticsModifier(box, new UiSemantics(UiRole.TextField, Prompt, shown) { Disabled = off });
            return new FocusModifier(meaning, new FocusKeys { Text = input, Focused = focused, Disabled = off });
        }
    }

    /// <summary>A search field's text between a magnifying glass and, once there's text, a button that empties it.</summary>
    private UiView SearchRow(UiView text, bool clears, Theme theme, ControlMetrics metrics)
    {
        var colors = theme.Colors;
        var change = OnChange;
        var clear = clears
            ? new SemanticsModifier(
                new Pressable(look => new Icon(IconName.Close).FontSize(metrics.FontSize).Foreground(look.Hovered ? colors.Foreground : colors.MutedForeground), () => change?.Invoke(""))
                {
                    Focusable = false,
                },
                new UiSemantics(UiRole.Button, "Clear"))
            : null;
        return new HStack(Spacing: MathF.Round(metrics.Gap * 0.75f))
        {
            new Icon(IconName.Search).FontSize(metrics.FontSize).Foreground(colors.MutedForeground),
            text,
            clear,
        };
    }
}

/// <summary>
/// A <see cref="TextField"/> for searching or filtering a list: a magnifying glass before the text, and a button after it
/// that empties it, which shows once there's text. It calls <paramref name="OnChange"/> as the text changes, and with an
/// empty text when the button is clicked. Filter the list with the text and hand the list the result.
/// </summary>
public sealed record SearchField(string Text, Action<string>? OnChange = null, bool Disabled = false) : UiView
{
    /// <summary>What it shows while it's empty, and what tests find it by.</summary>
    public string Prompt { get; init; } = "Search";

    /// <summary>What Enter does, with the text as it is.</summary>
    public Action<string>? OnSubmit { get; init; }

    public override UiView Body => new TextField(Prompt, Text, OnChange, Disabled) { OnSubmit = OnSubmit, Searches = true };
}

/// <summary>
/// A <see cref="TextField"/> for a password: it shows a dot for each character, and won't copy or cut. Tests
/// read the dots as its value, so check what the game kept instead.
/// </summary>
public sealed record SecureField(string Prompt, string Text, Action<string>? OnChange = null, bool Disabled = false) : UiView
{
    /// <summary>What Enter does, with the text as it is.</summary>
    public Action<string>? OnSubmit { get; init; }

    public override UiView Body => new TextField(Prompt, Text, OnChange, Disabled) { OnSubmit = OnSubmit, Secure = true };
}

/// <summary>
/// What a text field remembers between descriptions: the caret and selection, and an edit the game hasn't seen yet.
/// <see cref="Sent"/> counts the edits handed to the game, so a field described before the last one knows its text is old.
/// <see cref="Held"/> is the text the caret was last placed in, or null before it has been placed, so the field can
/// tell when the game has put another text in. <see cref="Half"/> is the first half of a surrogate pair being typed.
/// </summary>
internal readonly record struct TextFieldMemory(string? Draft, bool Delivered, int Sent, int Caret, int Anchor, string? Held = null, char? Half = null);

/// <summary>
/// A text field's editing, as focus drives it. Edits build on each other within a tick, before the game has
/// passed any of them back, and each reaches the game on the next tick.
/// </summary>
internal sealed class UiTextInput(State<TextFieldMemory> memory, TextField settings)
{
    private readonly int _born = memory.Value.Sent;

    public bool Secure => settings.Secure;
    public bool Multiline => !Secure && settings.Lines > 1;
    public bool SharesKeys => settings.SharesKeys;
    public bool SelectsOnFocus => settings.SelectsOnFocus;

    /// <summary>Whether Escape empties the field now, instead of letting go of it. It doesn't when the filter would undo that.</summary>
    public bool EscapeClears => settings.ClearsOnEscape && Edit.Text is { Length: > 0 } text && Kept("") != text;

    /// <summary>
    /// The text as the player last left it: an edit still on its way to the game, or one the game was handed after
    /// this field was described, or else what the game passed in. Text the game put in place of what the field last
    /// held has the caret at its end, as a completed command or a line from the history wants.
    /// </summary>
    public UiTextEdit Edit
    {
        get
        {
            var held = memory.Value;
            bool draft = held.Draft is not null && (!held.Delivered || held.Sent > _born);
            string text = draft ? held.Draft! : settings.Text;
            if (Multiline && text.Contains('\r'))
            {
                text = text.ReplaceLineEndings("\n");
            }

            // The caret was placed in other text than this, so the game put this in: the caret goes after it.
            bool replaced = !draft && (held.Held ?? "") != text;
            int caret = replaced ? text.Length : held.Caret;
            return new UiTextEdit(text, caret, replaced ? caret : held.Anchor).On(text);
        }
    }

    /// <summary>Types a character. The halves of a surrogate pair go in as one edit, so a filter never sees one alone.</summary>
    public void Type(char character, List<Action> callbacks)
    {
        var held = memory.Value;
        bool waits = char.IsHighSurrogate(character);
        if (waits || held.Half is not null)
        {
            memory.Value = held with { Half = waits ? character : null };
        }

        if (char.IsLowSurrogate(character) && held.Half is { } first)
        {
            Apply(Edit.Insert($"{first}{character}"), callbacks);
        }
        else if (!char.IsSurrogate(character))
        {
            Apply(Edit.Insert(character.ToString()), callbacks);
        }
    }

    /// <summary>Makes this the edit, and owes the game the new text if it changed.</summary>
    public void Apply(UiTextEdit next, List<Action> callbacks)
    {
        var held = memory.Value;
        next = Filtered(next);
        if (next.Text == Edit.Text)
        {
            memory.Value = held with { Caret = next.Caret, Anchor = next.Anchor, Held = next.Text };
            return;
        }

        memory.Value = held with { Draft = next.Text, Delivered = false, Caret = next.Caret, Anchor = next.Anchor, Held = next.Text };
        if (settings.OnChange is { } owed)
        {
            string sent = next.Text;
            callbacks.Add(() =>
            {
                // Only the last edit of a tick goes, carrying the ones before it.
                if (memory.Value is { Delivered: false } now && now.Draft == sent)
                {
                    owed(sent);
                    memory.Value = now with { Delivered = true, Sent = now.Sent + 1 };
                }
            });
        }
    }

    /// <summary>The edit with its text through the field's filter, or the field as it stands when that undoes the edit.</summary>
    private UiTextEdit Filtered(UiTextEdit next)
    {
        var before = Edit;
        if (settings.Filter is null || next.Text == before.Text)
        {
            return next;
        }

        // Only typing and pasting leave the caret past where the selection started. They're undone when none of what they
        // put in is kept, which would otherwise still delete the selection.
        string text = Kept(next.Text);
        bool inserts = next.Caret > before.SelectionStart;
        bool undone = inserts ? text != next.Text && text == Kept(before.Insert("").Text) : text == before.Text;
        return undone ? before : new UiTextEdit(text).MoveTo(Kept(next.Text[..next.Caret]).Length, false);
    }

    /// <summary>What the filter keeps of this text, without the half of a surrogate pair it may have cut in two.</summary>
    private string Kept(string text)
    {
        string kept = settings.Filter?.Invoke(text) ?? text;
        return string.Concat(kept.Where((character, at) => !char.IsSurrogate(character)
            || at + 1 < kept.Length && char.IsSurrogatePair(character, kept[at + 1])
            || at > 0 && char.IsSurrogatePair(kept[at - 1], character)));
    }

    public void Submit(List<Action> callbacks)
    {
        if (settings.OnSubmit is { } owed)
        {
            string done = Edit.Text;
            callbacks.Add(() => owed(done));
        }
    }
}

/// <summary>
/// The text in a text field, with the selection behind it and the caret, clipped to its frame and scrolled
/// so the caret stays in view. It's as tall as a line.
/// </summary>
internal sealed record TextInputView(string Shown, string Prompt, int Caret, int Anchor, bool Focused) : PrimitiveView
{
    internal override UiSize Measure(UiNode node, Proposal proposal)
    {
        float line = node.Tree.Atlas.Measure("Ag", node.Environment.Text, null).Height;
        var caret = node.Environment.Theme.Caret;
        float width = Shown.Length > 0 ? Width(node, Shown) + caret.Room : Width(node, Prompt) + caret.PromptInset;
        return new UiSize(proposal.Width ?? width, line);
    }

    internal override void Place(UiNode node, UiRect frame)
    {
    }

    internal override void Emit(UiNode node, UiDrawList draw)
    {
        var frame = node.Frame;
        var style = node.Environment.Text;
        var colors = node.Environment.Theme.Colors;
        var caret = node.Environment.Theme.Caret;
        float offset = Scrolled(node);
        draw.Nesting.PushClip(frame, 0f);
        if (Focused && Caret != Anchor)
        {
            float from = Width(node, Shown[..Math.Min(Caret, Anchor)]) - offset;
            float to = Width(node, Shown[..Math.Max(Caret, Anchor)]) - offset;
            draw.AddBox(new UiRect(frame.X + from, frame.Y, to - from, frame.Height), colors.Primary with { A = 0.35f }, 0f);
        }

        string content = Shown.Length > 0 ? Shown : Prompt;
        var look = Shown.Length > 0 ? style : style with { Color = colors.MutedForeground };

        // The caret stands before the prompt, not over its first letter.
        float start = Shown.Length > 0 ? frame.X - offset : frame.X + caret.PromptInset;
        var at = new UiRect(start, frame.Y, Width(node, content) + caret.Room, frame.Height);
        draw.AddText(content, at, look);
        node.Tree.Atlas.Draw(draw, content, look, at);
        if (Focused)
        {
            float x = frame.X + Width(node, Shown[..Caret]) - offset;
            caret.Draw(draw, x, frame.Y, frame.Height, style.Color);
        }

        draw.Nesting.PopClip();
    }

    /// <summary>Where in the text a point this far across the frame falls, at the nearest gap between characters.</summary>
    public int IndexAt(UiNode node, float x)
    {
        float across = x - node.Frame.X + node.Scroll.Offset;
        float before = 0f;
        for (int i = 1; i <= Shown.Length; i++)
        {
            float width = Width(node, Shown[..i]);
            if (across < (before + width) / 2f)
            {
                return i - 1;
            }

            before = width;
        }

        return Shown.Length;
    }

    private static float Width(UiNode node, string text) =>
        text.Length == 0 ? 0f : node.Tree.Atlas.Measure(text, node.Environment.Text with { LineLimit = 1 }, null).Width;

    /// <summary>How far the text is scrolled: no more than it takes to keep the caret in view, and kept from the last frame.</summary>
    private float Scrolled(UiNode node)
    {
        float caret = Width(node, Shown[..Caret]);
        float room = Math.Max(node.Frame.Width - node.Environment.Theme.Caret.Room, 0f);
        float whole = Width(node, Shown);
        float offset = Math.Clamp(node.Scroll.Offset, caret - room, caret);
        offset = Math.Clamp(offset, 0f, Math.Max(whole - room, 0f));
        node.Scroll.Offset = offset;
        return offset;
    }
}
