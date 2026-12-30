using System.IO.Hashing;
using System.Runtime.InteropServices;

namespace Super;

/// <summary>
/// Tells whether two versions of a C# file hold the same code. Hot reload sends no update for an edit that only
/// changes comments or layout, so such a save must not look like one that's waiting.
/// </summary>
internal static class CodeText
{
    /// <summary>What a file with no code in it hashes to, and so one that isn't there.</summary>
    public static readonly ulong Empty = Hash("");

    /// <summary>A hash of the code, without its comments and with its layout evened out.</summary>
    public static ulong Hash(ReadOnlySpan<char> text)
    {
        // What's kept is never longer than the text: a space is only written where the text had something to skip.
        var kept = new char[text.Length];
        int length = 0;
        bool skipped = false;
        int at = 0;
        while (at < text.Length)
        {
            int skip = SkippedLength(text[at..]);
            if (skip > 0)
            {
                at += skip;
                skipped = true;
                continue;
            }

            if (skipped && length > 0 && JoinsUp(kept[length - 1], text[at]))
            {
                kept[length++] = ' ';
            }

            skipped = false;
            int token = Math.Max(QuotedLength(text[at..]), 1);
            text.Slice(at, token).CopyTo(kept.AsSpan(length));
            length += token;
            at += token;
        }

        return XxHash64.HashToUInt64(MemoryMarshal.AsBytes(kept.AsSpan(0, length)));
    }

    /// <summary>Whether two characters could read as one word or operator without the space between them.</summary>
    private static bool JoinsUp(char before, char after) =>
        (IsWord(before) && IsWord(after)) || (IsOperator(before) && IsOperator(after));

    private static bool IsWord(char character) => char.IsLetterOrDigit(character) || character is '_' or '@';

    private static bool IsOperator(char character) => "+-*/%&|^<>=!?.:".Contains(character);

    /// <summary>How much of the start of the text is a comment, a space or a byte order mark. Zero when it's code.</summary>
    private static int SkippedLength(ReadOnlySpan<char> text)
    {
        if (char.IsWhiteSpace(text[0]) || text[0] == '\uFEFF')
        {
            return 1;
        }

        if (text.StartsWith("//"))
        {
            int end = text.IndexOfAny('\r', '\n');
            return end < 0 ? text.Length : end;
        }

        if (text.StartsWith("/*"))
        {
            int end = text[2..].IndexOf("*/");
            return end < 0 ? text.Length : end + 4;
        }

        return 0;
    }

    /// <summary>How long the string or character the text starts with is, or zero when it starts with neither.</summary>
    private static int QuotedLength(ReadOnlySpan<char> text)
    {
        if (text[0] == '\'')
        {
            return EscapedLength(text, '\'');
        }

        int prefix = text.IndexOfAnyExcept('@', '$');
        if (prefix < 0 || text[prefix] != '"')
        {
            return 0;
        }

        int quotes = text[prefix..].IndexOfAnyExcept('"');
        quotes = quotes < 0 ? text.Length - prefix : quotes;
        bool verbatim = text[..prefix].Contains('@');
        if (quotes >= 3 && !verbatim)
        {
            return prefix + RawLength(text[prefix..], quotes);
        }

        return prefix + (verbatim ? VerbatimLength(text[prefix..]) : EscapedLength(text[prefix..], '"'));
    }

    /// <summary>Up to a closing quote with no backslash before it, or the end of the line, where it must close.</summary>
    private static int EscapedLength(ReadOnlySpan<char> text, char quote)
    {
        for (int at = 1; at < text.Length; at++)
        {
            if (text[at] == quote)
            {
                return at + 1;
            }

            if (text[at] is '\r' or '\n')
            {
                return at;
            }

            if (text[at] == '\\')
            {
                at++;
            }
        }

        return text.Length;
    }

    /// <summary>Up to a quote that isn't one of a pair, as a pair stands for one quote in the string.</summary>
    private static int VerbatimLength(ReadOnlySpan<char> text)
    {
        for (int at = 1; at < text.Length; at++)
        {
            if (text[at] != '"')
            {
                continue;
            }

            if (at + 1 == text.Length || text[at + 1] != '"')
            {
                return at + 1;
            }

            at++;
        }

        return text.Length;
    }

    /// <summary>Up to as many quotes in a row as the string opened with.</summary>
    private static int RawLength(ReadOnlySpan<char> text, int quotes)
    {
        int end = text[quotes..].IndexOf(text[..quotes]);
        return end < 0 ? text.Length : end + (2 * quotes);
    }
}
