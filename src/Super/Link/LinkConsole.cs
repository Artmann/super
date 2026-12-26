using System.Text;

namespace Super;

/// <summary>
/// Hears what the game prints, to its output and to its errors, and tells the program on the link when that asked for
/// it. Everything is still printed as before.
/// </summary>
internal sealed class LinkConsole : IDisposable
{
    private readonly TextWriter _out = Console.Out;
    private readonly TextWriter _error = Console.Error;
    private volatile LinkCaller? _caller;

    /// <summary>Hears what's printed from now on. Make it before the game, parts of which keep the console they find.</summary>
    public LinkConsole()
    {
        Console.SetOut(new Heard(_out, "log", this));
        Console.SetError(new Heard(_error, "error", this));
    }

    /// <summary>Who is on the line, or null. Whatever thread prints looks at it.</summary>
    public LinkCaller? Caller
    {
        get => _caller;
        set => _caller = value;
    }

    public void Dispose()
    {
        Console.SetOut(_out);
        Console.SetError(_error);
    }

    /// <summary>
    /// Passes what's printed on and gathers it into lines. The console locks round it, so one thread at a time is here,
    /// and every other way to write ends in one of these three.
    /// </summary>
    private sealed class Heard(TextWriter printed, string verb, LinkConsole console) : TextWriter(printed.FormatProvider)
    {
        private readonly StringBuilder _line = new();

        public override Encoding Encoding => printed.Encoding;

        public override void Write(char value)
        {
            printed.Write(value);
            Hear([value]);
        }

        public override void Write(char[] buffer, int index, int count)
        {
            printed.Write(buffer, index, count);
            Hear(buffer.AsSpan(index, count));
        }

        public override void Write(string? value)
        {
            printed.Write(value);
            Hear(value);
        }

        public override void Flush() => printed.Flush();

        private void Hear(ReadOnlySpan<char> text)
        {
            if (console.Caller is not { WatchesLog: true, Gone: false } caller)
            {
                _line.Clear();
                return;
            }

            for (int end = text.IndexOf('\n'); end >= 0; end = text.IndexOf('\n'))
            {
                _line.Append(text[..end]);
                caller.Print($"{verb} {LinkLines.Quoted(_line.ToString().TrimEnd('\r'))}");
                _line.Clear();
                text = text[(end + 1)..];
            }

            _line.Append(text);
        }
    }
}
