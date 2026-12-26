using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Net.Sockets;
using System.Text;

namespace Super;

/// <summary>What a program on the link asked for and the game hasn't taken yet. A thread of its own reads it off the line.</summary>
/// <param name="answers">What waits to be sent back.</param>
internal sealed class LinkInbox(NetworkStream line, LinkOutbox answers)
{
    /// <summary>How many requests wait for the game, or answers for the program, before it has to wait with the next.</summary>
    private const int Most = 1000;

    // Made here and not by the thread that reads, which may come after the line was cut: a cut line has no reader.
    private readonly StreamReader _reader = new(line, Encoding.UTF8);
    private readonly BlockingCollection<string> _requests = new(Most);

    /// <summary>Whether the program said it won't ask for more, by closing its side of the line, and everything it asked was taken.</summary>
    public bool IsDone => _requests.IsCompleted;

    /// <summary>
    /// The next thing it asked for, if there is one. A program that doesn't read its answers gets no more of them, so
    /// they can't pile up.
    /// </summary>
    public bool TryTake([MaybeNullWhen(false)] out string request)
    {
        request = null;
        return answers.Said < Most && _requests.TryTake(out request);
    }

    /// <summary>Takes in no more.</summary>
    public void Close() => _requests.CompleteAdding();

    /// <summary>Reads until the program has no more to ask, and returns true, or false when the line was cut.</summary>
    public bool Read(CancellationToken ended)
    {
        try
        {
            while (_reader.ReadLineAsync(ended).AsTask().GetAwaiter().GetResult() is { } request)
            {
                _requests.Add(request, ended);
            }

            Close();
            return true;
        }
        catch (Exception cut) when (cut is IOException or InvalidOperationException or OperationCanceledException)
        {
            return false;
        }
    }
}
