namespace Super.Ui;

/// <summary>
/// What the editing keys do in a focused text field. Ctrl, or Command on a Mac, moves by words and reaches the
/// clipboard, and Shift stretches the selection.
/// </summary>
internal static class UiTextKeys
{
    /// <summary>
    /// The keys that do the same in a text field as anywhere: Tab, up and down move on, Enter submits, Escape lets go.
    /// Escape stays in a field it clears.
    /// A field that shares its keys keeps up and down, which the game is reading.
    /// </summary>
    public static bool LeavesField(Key key, UiTextInput text) =>
        key == Key.Tab || key == Key.Escape && !text.EscapeClears
        || !text.Multiline && (key is Key.Enter or Key.KeyPadEnter || !text.SharesKeys && key is Key.Up or Key.Down);

    /// <summary>
    /// Edits the text for this key. A text field takes every key but the modifiers and the function keys, so
    /// typing a name doesn't also walk the player around. Returns whether it took the key.
    /// </summary>
    public static bool Press(Key key, UiNode node, UiTextInput text, KeyFeed keys, List<Action> callbacks)
    {
        if (key is >= Key.LeftShift and <= Key.RightSuper or >= Key.F1 and <= Key.F25)
        {
            return false;
        }

        if (key == Key.Escape)
        {
            text.Apply(new UiTextEdit("", 0, 0), callbacks);
            return true;
        }

        var edit = text.Edit;
        bool command = keys.Command;
        var next = MultilineMove(key, node, edit, keys) ?? Moved(key, edit, command, keys.Shift)
            ?? Clipped(key, edit, command, text, keys.Clipboard);
        if (next is { } changed)
        {
            text.Apply(changed, callbacks);
        }

        return true;
    }

    public static int IndexAt(UiNode stop, System.Numerics.Vector2 position, int fallback)
    {
        if (UiFocusStops.Below<TextInputView>(stop) is { View: TextInputView shown } single)
        {
            return shown.IndexAt(single, position.X);
        }

        return UiFocusStops.Below<MultilineInputView>(stop) is { View: MultilineInputView lines } multi
            ? lines.IndexAt(multi, position)
            : fallback;
    }

    /// <summary>Whether this is the bar of a text field's own scroll view, which scrolls the text and leaves focus and the caret.</summary>
    public static bool OnBar(UiNode? stop, UiNode? hit, System.Numerics.Vector2 position)
    {
        if (stop is not { View: FocusModifier { Keys.Text: not null } } || hit is not { View: ScrollView scroll })
        {
            return false;
        }

        var at = hit.ToLayout(position);
        return scroll.BarOf(hit).Contains(at.X, at.Y);
    }

    private static UiTextEdit? MultilineMove(Key key, UiNode node, UiTextEdit edit, KeyFeed keys)
    {
        if (key is not (Key.Up or Key.Down or Key.Home or Key.End or Key.Enter or Key.KeyPadEnter)
            || UiFocusStops.Below<MultilineInputView>(node) is not { } field)
        {
            return null;
        }

        if (key is Key.Enter or Key.KeyPadEnter)
        {
            return edit.Insert("\n");
        }

        if (keys.Command && key is Key.Home or Key.End)
        {
            return null;
        }

        var layout = MultilineInputView.Layout(field, edit.Text);
        int index = key switch
        {
            Key.Up => layout.Move(edit.Caret, -1),
            Key.Down => layout.Move(edit.Caret, 1),
            _ => layout.Edge(layout.Row(edit.Caret), end: key == Key.End),
        };
        return edit.MoveTo(index, keys.Shift);
    }

    private static UiTextEdit? Moved(Key key, UiTextEdit edit, bool word, bool extend) => key switch
    {
        Key.Left => edit.Move(-1, word, extend),
        Key.Right => edit.Move(1, word, extend),
        Key.Home => edit.MoveTo(0, extend),
        Key.End => edit.MoveTo(edit.Text.Length, extend),
        Key.Backspace => edit.Backspace(word),
        Key.Delete => edit.Delete(word),
        _ => null,
    };

    /// <summary>Select all and the clipboard. A secure field won't give its text away.</summary>
    private static UiTextEdit? Clipped(Key key, UiTextEdit edit, bool command, UiTextInput field, GameClipboard clipboard)
    {
        if (!command)
        {
            return null;
        }

        bool gives = !field.Secure && edit.HasSelection;
        switch (key)
        {
            case Key.A:
                return edit.SelectAll();
            case Key.C when gives:
                clipboard.Text = edit.Selected;
                return null;
            case Key.X when gives:
                clipboard.Text = edit.Selected;
                return edit.Insert("");
            case Key.V:
                return edit.Insert(Pasted(clipboard.Text, field.Multiline));
            default:
                return null;
        }
    }

    /// <summary>A field holds one line, so pasted line breaks become spaces and other control characters go.</summary>
    private static string Pasted(string text, bool multiline) =>
        multiline ? string.Concat(text.ReplaceLineEndings("\n").Where(character => character == '\n' || !char.IsControl(character)))
            : string.Concat(text.ReplaceLineEndings(" ").Where(character => !char.IsControl(character)));
}
