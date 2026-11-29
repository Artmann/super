using System.Runtime.InteropServices;

namespace Rendition.Gpu;

/// <summary>
/// The storage behind a <see cref="CommandList"/>: a growing int array and which kind of pass is
/// open. The array is kept between frames, so once grown it allocates nothing.
/// </summary>
internal sealed class CommandWords
{
    private int[] _words = new int[256];
    private int _count;
    private PassKind _pass;

    public ReadOnlySpan<int> All => _words.AsSpan(0, _count);

    /// <summary>Opens a pass of <paramref name="kind"/>, throwing when one is open already.</summary>
    public void Begin(PassKind kind, string command)
    {
        if (_pass != PassKind.None)
        {
            throw new InvalidOperationException($"{command} was called inside a pass that has not ended.");
        }

        _pass = kind;
    }

    public void End()
    {
        if (_pass == PassKind.None)
        {
            throw new InvalidOperationException("EndPass was called with no pass begun.");
        }

        _pass = PassKind.None;
    }

    /// <summary>Throws <paramref name="message"/> unless the open pass is <paramref name="kind"/>.</summary>
    public void Require(PassKind kind, string message)
    {
        if (_pass != kind)
        {
            throw new InvalidOperationException(message);
        }
    }

    public void Clear()
    {
        _count = 0;
        _pass = PassKind.None;
    }

    public void Write(Command command, ReadOnlySpan<int> arguments)
    {
        var words = Take(1 + arguments.Length);
        words[0] = (int)command;
        arguments.CopyTo(words[1..]);
    }

    /// <summary>
    /// Writes <paramref name="command"/>, <paramref name="argument"/>, the byte count, and the bytes four to a word in
    /// memory order, padded with zeros.
    /// </summary>
    public void Write(Command command, int argument, ReadOnlySpan<byte> bytes)
    {
        var words = Take(3 + (bytes.Length + 3) / 4);
        words[0] = (int)command;
        words[1] = argument;
        words[2] = bytes.Length;
        var data = words[3..];
        if (data.Length > 0)
        {
            data[^1] = 0;
        }

        bytes.CopyTo(MemoryMarshal.AsBytes(data));
    }

    public Span<int> Take(int count)
    {
        if (_count + count > _words.Length)
        {
            Array.Resize(ref _words, Math.Max(_words.Length * 2, _count + count));
        }

        var words = _words.AsSpan(_count, count);
        _count += count;
        return words;
    }
}

/// <summary>Which kind of pass a <see cref="CommandList"/> has open.</summary>
internal enum PassKind
{
    None,
    Render,
    Compute,
}
