namespace Super;

/// <summary>
/// A cooked folder's own manifest and those the game mounted, and the two together, which is what every name is looked
/// up in. Only the game's thread changes them; any thread may look a name up.
/// </summary>
internal sealed class FolderManifests
{
    private readonly List<ContentManifest> _mounts = [];
    private ContentManifest _own = ContentManifest.Empty;
    private volatile ContentManifest _all = ContentManifest.Empty;

    /// <summary>The folder's own names with every mounted one.</summary>
    public ContentManifest All => _all;

    /// <summary>The target the folder's own content was cooked for, or empty when it has no manifest.</summary>
    public string Target => _own.Target;

    /// <summary>Takes the folder's own manifest, read again, keeping what was mounted.</summary>
    public void Read(ContentManifest own)
    {
        _own = own;
        _all = Combine();
    }

    /// <summary>
    /// Adds a mounted manifest's names. A name the content already has must hold the same object, or nothing is added
    /// and this throws a <see cref="ContentException"/> naming each clash.
    /// </summary>
    public void Mount(ContentManifest mounted)
    {
        ContentMounting.RequireNoClashes(_all, mounted);
        _mounts.Add(mounted);
        _all = Combine();
    }

    /// <summary>Takes a mounted manifest's names away again, as when its data couldn't be read.</summary>
    public void Unmount(ContentManifest mounted)
    {
        _mounts.Remove(mounted);
        _all = Combine();
    }

    /// <summary>
    /// The folder's own manifest with each mounted one added in turn. A name already there keeps what it held, so
    /// content cooked again while the game runs can't make a mounted name take an object over.
    /// </summary>
    private ContentManifest Combine()
    {
        if (_mounts.Count == 0)
        {
            return _own;
        }

        var assets = new Dictionary<string, ManifestEntry>(_own.Assets, StringComparer.Ordinal);
        var objects = new HashSet<string>(_own.Objects, StringComparer.Ordinal);
        foreach (var mounted in _mounts)
        {
            foreach (var (name, entry) in mounted.Assets)
            {
                assets.TryAdd(name, entry);
            }

            objects.UnionWith(mounted.Objects);
        }

        return new ContentManifest(_own.Target, assets, objects, _own.Formats);
    }
}
