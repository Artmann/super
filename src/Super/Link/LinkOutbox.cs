using System.Collections.Concurrent;

namespace Super;

/// <summary>
/// The lines that wait to be sent on a game's link. Any thread adds to it without waiting: when too many are there
/// already, a line is dropped and counted, and the program that didn't keep up is told how many it missed.
/// </summary>
internal sealed class LinkOutbox
{
    /// <summary>How many lines wait before the next ones are dropped.</summary>
    public const int Most = 10_000;

    private readonly ConcurrentQueue<string> _lines = new();
    private int _waiting;
    private int _dropped;

    public void Add(string line)
    {
        if (Interlocked.Increment(ref _waiting) > Most)
        {
            Interlocked.Decrement(ref _waiting);
            Interlocked.Increment(ref _dropped);
            return;
        }

        _lines.Enqueue(line);
    }

    /// <summary>Moves what waits to the lines about to be sent.</summary>
    public void Empty(LinkLines lines)
    {
        while (_lines.TryDequeue(out string? line))
        {
            Interlocked.Decrement(ref _waiting);
            lines.Add(line);
        }

        int dropped = Interlocked.Exchange(ref _dropped, 0);
        if (dropped > 0)
        {
            lines.Add($"dropped {dropped}");
        }
    }
}
