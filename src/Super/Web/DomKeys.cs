namespace Super;

/// <summary>
/// The browser's key codes, as <c>KeyboardEvent.code</c> names them, mapped to <see cref="Key"/>. A code names where a key
/// sits, not what it types, so W A S D stay put on any layout, as they do in a window. Browsers name F1 to F24 only, and
/// nothing is <see cref="Key.World2"/>.
/// </summary>
internal static class DomKeys
{
    // Keys with a name of their own; letters, digits, the number pad's digits and F keys are added in a loop.
    private static readonly (string Code, Key Key)[] Named =
    [
        ("Space", Key.Space),
        ("Quote", Key.Apostrophe),
        ("Comma", Key.Comma),
        ("Minus", Key.Minus),
        ("Period", Key.Period),
        ("Slash", Key.Slash),
        ("Semicolon", Key.Semicolon),
        ("Equal", Key.Equal),
        ("BracketLeft", Key.LeftBracket),
        ("Backslash", Key.Backslash),
        ("BracketRight", Key.RightBracket),
        ("Backquote", Key.GraveAccent),
        ("IntlBackslash", Key.World1),
        ("Escape", Key.Escape),
        ("Enter", Key.Enter),
        ("Tab", Key.Tab),
        ("Backspace", Key.Backspace),
        ("Insert", Key.Insert),
        ("Delete", Key.Delete),
        ("ArrowRight", Key.Right),
        ("ArrowLeft", Key.Left),
        ("ArrowDown", Key.Down),
        ("ArrowUp", Key.Up),
        ("PageUp", Key.PageUp),
        ("PageDown", Key.PageDown),
        ("Home", Key.Home),
        ("End", Key.End),
        ("CapsLock", Key.CapsLock),
        ("ScrollLock", Key.ScrollLock),
        ("NumLock", Key.NumLock),
        ("PrintScreen", Key.PrintScreen),
        ("Pause", Key.Pause),
        ("NumpadDecimal", Key.KeyPadDecimal),
        ("NumpadDivide", Key.KeyPadDivide),
        ("NumpadMultiply", Key.KeyPadMultiply),
        ("NumpadSubtract", Key.KeyPadSubtract),
        ("NumpadAdd", Key.KeyPadAdd),
        ("NumpadEnter", Key.KeyPadEnter),
        ("NumpadEqual", Key.KeyPadEqual),
        ("ShiftLeft", Key.LeftShift),
        ("ControlLeft", Key.LeftControl),
        ("AltLeft", Key.LeftAlt),
        ("MetaLeft", Key.LeftSuper),
        ("ShiftRight", Key.RightShift),
        ("ControlRight", Key.RightControl),
        ("AltRight", Key.RightAlt),
        ("MetaRight", Key.RightSuper),
        ("ContextMenu", Key.Menu),
    ];

    // After Named, which it reads: static fields start in the order they are written.
    private static readonly Dictionary<string, Key> Table = Build();

    /// <summary>Every code that maps to a key.</summary>
    public static IEnumerable<string> Codes => Table.Keys;

    /// <summary>The key a DOM code names, or false for a code no key has, such as <c>Lang1</c>.</summary>
    public static bool TryMap(string code, out Key key) => Table.TryGetValue(code, out key);

    private static Dictionary<string, Key> Build()
    {
        var table = new Dictionary<string, Key>(StringComparer.Ordinal);
        foreach (var (code, key) in Named)
        {
            table[code] = key;
        }

        for (char letter = 'A'; letter <= 'Z'; letter++)
        {
            table[$"Key{letter}"] = Key.A + (letter - 'A');
        }

        for (int digit = 0; digit <= 9; digit++)
        {
            table[$"Digit{digit}"] = Key.D0 + digit;
            table[$"Numpad{digit}"] = Key.KeyPad0 + digit;
        }

        for (int number = 1; number <= 24; number++)
        {
            table[$"F{number}"] = Key.F1 + (number - 1);
        }

        return table;
    }
}
