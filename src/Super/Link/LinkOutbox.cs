using System.Collections.Concurrent;

namespace Super;

/// <summary>
/// The lines that wait to be sent on a game's link. Any thread adds to it without waiting. When too many of the lines
/// the game printed are there already, the next is dropped and counted, and the program that didn't keep up is told how
/// many it missed. What the link itself says, such as an answer, is never dropped.
/// </summary>
internal sealed class LinkOutbox
{
    /// <summary>How many printed lines wait before the next ones are dropped.</summary>
    public const int Most = 10_000;

    private readonly ConcurrentQueue<(string Line, bool Printed)> _lines = new();
    private int _waiting;
    private int _said;
    private int _dropped;

    /// <summary>How many of the link's own lines wait.</summary>
    public int Said => Volatile.Read(ref _said);

    /// <summary>Adds a line of the link's own.</summary>
    public void Say(string line)
    {
        Interlocked.Increment(ref _said);
        _lines.Enqueue((line, false));
    }

    /// <summary>Adds a line the game printed, or drops it.</summary>
    public void Print(string line)
    {
        if (Interlocked.Increment(ref _waiting) > Most)
        {
            Interlocked.Decrement(ref _waiting);
            Interlocked.Increment(ref _dropped);
            return;
        }

        _lines.Enqueue((line, true));
    }

    /// <summary>Moves what waits to the lines about to be sent.</summary>
    public void Empty(LinkLines lines)
    {
        while (_lines.TryDequeue(out var next))
        {
            Interlocked.Decrement(ref next.Printed ? ref _waiting : ref _said);
            lines.Add(next.Line);
        }

        int dropped = Interlocked.Exchange(ref _dropped, 0);
        if (dropped > 0)
        {
            lines.Add($"dropped {dropped}");
        }
    }
}
