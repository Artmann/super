namespace Super;

/// <summary>
/// The pack files of a published content folder, read an object at a time. A folder may hold only some of the packs its
/// index names, as a page in a browser does, which fetches the others from its server.
/// </summary>
internal sealed class FolderPacks
{
    private readonly string _folder;
    private readonly bool[] _here;

    private FolderPacks(string folder, PackIndex index)
    {
        _folder = folder;
        Index = index;
        _here = [.. index.Packs.Select(pack => File.Exists(PathOf(pack)))];
    }

    /// <summary>Every packed object the folder's index names, whether its pack is in the folder or not.</summary>
    public PackIndex Index { get; }

    /// <summary>The folder's packs, or null when it has no <c>packs.index</c>, as a folder of loose objects doesn't.</summary>
    /// <exception cref="ContentException">The index can't be read.</exception>
    public static FolderPacks? In(string folder)
    {
        string path = Path.Combine(folder, PackIndex.FileName);
        return File.Exists(path) ? new FolderPacks(folder, PackIndex.Parse(File.ReadAllBytes(path), path)) : null;
    }

    /// <summary>Whether the object is in a pack that's in the folder.</summary>
    public bool Holds(string hash) => Index.Objects.TryGetValue(hash, out var packed) && _here[packed.Pack];

    /// <summary>
    /// The bytes of an object the folder <see cref="Holds"/>. The pack is opened for this read alone and stays open to
    /// other readers. <paramref name="what"/> names the object in a problem.
    /// </summary>
    /// <exception cref="ContentException">The pack is shorter than the index says, or the object's bytes are damaged.</exception>
    public byte[] Read(string hash, string what)
    {
        var packed = Index.Objects[hash];
        var stored = new byte[packed.Stored];
        using (var handle = File.OpenHandle(PathOf(Index.Packs[packed.Pack]), FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
        {
            int read = 0;
            while (read < stored.Length)
            {
                int got = RandomAccess.Read(handle, stored.AsSpan(read), packed.Offset + read);
                if (got == 0)
                {
                    break;
                }

                read += got;
            }

            if (read < stored.Length)
            {
                stored = stored[..read];
            }
        }

        return PackIndex.Unpack(stored, packed, what);
    }

    private string PathOf(string pack) => Path.Combine(_folder, "packs", pack);
}
