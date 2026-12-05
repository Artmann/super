using System.Security.Cryptography;

namespace Super;

/// <summary>
/// Brings objects the content folder doesn't hold from the game's <see cref="IContentSource"/>s, trying them in order,
/// and keeps what arrives. Each object is fetched once: asking again while it comes, or after it came, gets the same
/// task. Bytes whose SHA-256 isn't the hash they were asked by are refused, and the next source is tried. A fetch that
/// failed stays failed, so nothing hammers a server that is down, until <see cref="Retry"/>.
/// </summary>
internal sealed class ObjectArrivals(IReadOnlyList<IContentSource> sources)
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, byte[]> _arrived = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Task<byte[]>> _fetches = new(StringComparer.Ordinal);

    /// <summary>The sources, in the order they're tried.</summary>
    public IReadOnlyList<IContentSource> Sources => sources;

    /// <summary>The bytes of an object that has arrived.</summary>
    public bool TryArrived(string hash, out byte[] bytes)
    {
        lock (_lock)
        {
            return _arrived.TryGetValue(hash, out bytes!);
        }
    }

    /// <summary>The object's bytes once they arrive. It fails with a <see cref="ContentException"/> when no source gives them.</summary>
    public Task<byte[]> Fetch(string hash)
    {
        lock (_lock)
        {
            if (_fetches.TryGetValue(hash, out var fetch))
            {
                return fetch;
            }

            // On the thread pool, which in a browser is the page's one thread, and never on the caller's own context.
            // A desktop read waits for the fetch, and a fetch that came back to the waiting thread would never run.
            // Started off the caller's stack, so a source that answers at once can't run the rest inside the lock.
            fetch = Task.Run(() => Bring(hash));
            _fetches[hash] = fetch;
            return fetch;
        }
    }

    /// <summary>Done when every fetch under way now has ended, well or not, or null when none is under way.</summary>
    public Task? Pending()
    {
        lock (_lock)
        {
            var pending = _fetches.Values.Where(fetch => !fetch.IsCompleted).ToList();
            return pending.Count == 0 ? null : Task.WhenAll(pending).ContinueWith(_ => { }, TaskScheduler.Default);
        }
    }

    /// <summary>Forgets the fetches that failed, so the next ask for each starts it again.</summary>
    public void Retry()
    {
        lock (_lock)
        {
            foreach (var (hash, fetch) in _fetches.Where(pair => pair.Value.IsFaulted || pair.Value.IsCanceled).ToList())
            {
                _fetches.Remove(hash);
            }
        }
    }

    private async Task<byte[]> Bring(string hash)
    {
        var refused = new List<string>();
        foreach (var source in sources)
        {
            byte[]? bytes;
            try
            {
                bytes = await source.Read(hash, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception problem)
            {
                refused.Add($"{Describe(source)} failed: {problem.Message}");
                continue;
            }

            if (bytes is null)
            {
                continue;
            }

            if (!Matches(bytes, hash))
            {
                refused.Add($"{Describe(source)} gave bytes that don't match the hash, so they were refused.");
                continue;
            }

            lock (_lock)
            {
                _arrived[hash] = bytes;
            }

            await KeepEverywhereBut(source, hash, bytes).ConfigureAwait(false);
            return bytes;
        }

        string reasons = refused.Count == 0 ? "no content source has it" : string.Join(" ", refused);
        throw new ContentException([$"The object {hash} didn't arrive: {reasons}"]);
    }

    private async Task KeepEverywhereBut(IContentSource from, string hash, byte[] bytes)
    {
        foreach (var source in sources)
        {
            if (ReferenceEquals(source, from))
            {
                continue;
            }

            try
            {
                await source.Arrived(hash, bytes, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception problem)
            {
                Console.Error.WriteLine($"{Describe(source)} couldn't keep the object {hash}: {problem.Message}");
            }
        }
    }

    /// <summary>Whether the bytes are what the hash, a SHA-256 in lowercase hex, names.</summary>
    internal static bool Matches(byte[] bytes, string hash) =>
        Convert.ToHexStringLower(SHA256.HashData(bytes)) == hash;

    private static string Describe(IContentSource source) => source switch
    {
        HttpSource http => $"The server at {http.Address}",
        FolderSource folder => $"The folder {folder.Folder}",
        _ => source.GetType().Name,
    };
}
