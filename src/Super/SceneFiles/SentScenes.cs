using System.Security.Cryptography;

namespace Super;

/// <summary>
/// The game's cooked files with the scenes and prefabs over them that a program on the link sent, which it has saved too
/// and which haven't been cooked yet. A sent file stands in for the cooked one until that has caught up with it.
/// </summary>
/// <param name="cooked">The files as they were last cooked.</param>
internal sealed class SentScenes(IContentFiles cooked) : IContentFiles
{
    /// <summary>What stands for a file the cooked content doesn't have.</summary>
    private const string NoFile = "";

    private Dictionary<string, Sent> _sent = new(StringComparer.Ordinal);

    /// <summary>A file as it was last sent.</summary>
    /// <param name="Text">What's in it.</param>
    /// <param name="Hash">What tells its text from another.</param>
    /// <param name="Older">The cooked text it replaced and the texts sent since, which a slow cook may still bring.</param>
    private sealed record Sent(byte[] Text, string Hash, IReadOnlySet<string> Older);

    /// <summary>
    /// Has these files stand in for the cooked ones, all of them or, when <paramref name="read"/> says what's wrong or
    /// throws, none. Gives what's wrong, or null.
    /// </summary>
    public string? Put(IReadOnlyDictionary<string, byte[]> files, Func<string?> read)
    {
        var before = _sent;
        var next = new Dictionary<string, Sent>(before, StringComparer.Ordinal);
        foreach (var (path, text) in files)
        {
            IEnumerable<string> older = before.TryGetValue(path, out var last) ? [.. last.Older, last.Hash] : [CookedHash(path)];
            next[path] = new Sent(text, HashOf(text), older.ToHashSet(StringComparer.Ordinal));
        }

        bool isIn = false;
        _sent = next;
        try
        {
            string? problem = read();
            isIn = problem is null;
            return problem;
        }
        finally
        {
            if (!isIn)
            {
                _sent = before;
            }
        }
    }

    /// <summary>
    /// Lets go of the sent files the cooked content has caught up with, once it was read again, and of those that
    /// something else has saved since. One that's cooked as it was before it was sent is still on its way.
    /// </summary>
    public void Settle() =>
        _sent = _sent.Where(sent => IsOnItsWay(sent.Key, sent.Value)).ToDictionary(StringComparer.Ordinal);

    public ContentKind? KindOf(string name) => _sent.ContainsKey(name) ? ContentKind.Data : cooked.KindOf(name);

    public IReadOnlyList<string>? List(string folder)
    {
        string[] sent = [.. _sent.Keys.Where(path => path.StartsWith(folder + "/", StringComparison.Ordinal))];
        return sent.Length == 0 ? cooked.List(folder) : [.. sent.Union(cooked.List(folder) ?? []).Order(StringComparer.Ordinal)];
    }

    public byte[] Read(string name) => _sent.TryGetValue(name, out var sent) ? sent.Text : cooked.Read(name);

    public Stream Open(string name) => _sent.ContainsKey(name) ? new MemoryStream(Read(name), writable: false) : cooked.Open(name);

    public Stream OpenObject(string hash) => cooked.OpenObject(hash);

    public IReadOnlyList<string> Parts(string name) => cooked.Parts(name);

    public string HashOf(string name) => _sent.TryGetValue(name, out var sent) ? sent.Hash : cooked.HashOf(name);

    private static string HashOf(ReadOnlyMemory<byte> text) => Convert.ToHexStringLower(SHA256.HashData(text.Span));

    /// <summary>What tells the cooked text of a file from another. A byte order mark isn't part of it, as what's sent may leave that out.</summary>
    private string CookedHash(string path) => cooked.KindOf(path) is null ? NoFile : HashOf(ContentJson.Read(cooked, path));

    private bool IsOnItsWay(string path, Sent sent) => CookedHash(path) is var now && now != sent.Hash && sent.Older.Contains(now);
}
