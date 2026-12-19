namespace Super;

/// <summary>
/// The objects of a cooked folder by hash: read from the folder when it holds them, in its pack files or as a file
/// each, and otherwise brought from the game's sources by <see cref="Arrivals"/>.
/// </summary>
internal sealed class FolderObjects(string folder, IReadOnlyList<IContentSource>? sources)
{
    private readonly Lock _mounting = new();

    /// <summary>The folder's pack files, or null for a folder of loose objects, as a build's is.</summary>
    public FolderPacks? Packs { get; } = FolderPacks.In(folder);

    private volatile ObjectArrivals? _arrivals = sources is { Count: > 0 } ? new ObjectArrivals(sources) : null;

    /// <summary>Brings the objects the folder doesn't hold, or null when it has no sources.</summary>
    public ObjectArrivals? Arrivals => _arrivals;

    /// <summary>
    /// Fetches the objects in <paramref name="holds"/> from <paramref name="source"/> too, after the sources the folder
    /// has, which aren't asked for them when they list what they hold.
    /// </summary>
    public void Mount(IContentSource source, IEnumerable<string> holds)
    {
        lock (_mounting)
        {
            if (_arrivals is null)
            {
                _arrivals = new ObjectArrivals([]);
            }

            _arrivals.Add(source, holds);
        }
    }

    /// <summary>
    /// Whether reading an object that has to be fetched waits for it. Everywhere but a browser it does, so the game
    /// reads as it would from the folder. A browser can't wait, so the read throws <see cref="ObjectNotHereException"/>
    /// and the loader comes back to it once the object has arrived.
    /// </summary>
    public bool WaitsForObjects { get; set; } = !OperatingSystem.IsBrowser();

    /// <summary>The object's bytes. <paramref name="what"/> names it in a problem.</summary>
    public byte[] Read(string hash, string what)
    {
        if (Packs is not null && Packs.Holds(hash))
        {
            return Packs.Read(hash, what);
        }

        string path = PathOf(hash);
        if (Arrivals is null || File.Exists(path))
        {
            return File.ReadAllBytes(path);
        }

        return Arrived(hash, what);
    }

    /// <summary>
    /// Reads the object as the caller goes, with a buffer small enough to stay off the large object heap. A file stays
    /// open to deleting and replacing, so a cook running beside the game isn't stopped by a load in progress.
    /// A packed object is read whole, since it's stored deflated.
    /// </summary>
    public Stream Open(string hash, string what)
    {
        if (Packs is not null && Packs.Holds(hash))
        {
            return new MemoryStream(Packs.Read(hash, what), writable: false);
        }

        string path = PathOf(hash);
        if (Arrivals is null || File.Exists(path))
        {
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, bufferSize: 1 << 16);
        }

        return new MemoryStream(Arrived(hash, what), writable: false);
    }

    /// <summary>
    /// Starts bringing the objects of these hashes that the folder doesn't hold, and is done when all have arrived. It
    /// fails with a <see cref="ContentException"/> when one can't.
    /// </summary>
    public Task Fetch(IEnumerable<string> hashes) => Task.WhenAll(Fetches(hashes));

    /// <summary>
    /// Starts bringing the objects of these hashes that the folder doesn't hold, and gives each one's fetch. Whoever
    /// polls them sees each end as it ends, where a task joining them ends a moment later, on another thread.
    /// </summary>
    public List<Task<byte[]>> Fetches(IEnumerable<string> hashes)
    {
        if (Arrivals is null)
        {
            return [];
        }

        return hashes
            .Where(hash => !(Packs is not null && Packs.Holds(hash)) && !File.Exists(PathOf(hash)))
            .Select(Arrivals.Fetch)
            .ToList();
    }

    private string PathOf(string hash) => Path.Combine(folder, ContentManifest.ObjectPath(hash));

    /// <summary>
    /// The bytes of an object the folder doesn't hold, once they've arrived. When they haven't, this waits for them, or
    /// throws <see cref="ObjectNotHereException"/> where it can't wait.
    /// </summary>
    private byte[] Arrived(string hash, string what)
    {
        if (Arrivals!.TryArrived(hash, out var bytes))
        {
            return bytes;
        }

        var fetch = Arrivals.Fetch(hash);
        if (!WaitsForObjects && !fetch.IsCompletedSuccessfully)
        {
            throw new ObjectNotHereException(what, fetch);
        }

        return fetch.GetAwaiter().GetResult();
    }
}
