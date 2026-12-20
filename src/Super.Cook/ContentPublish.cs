using System.IO.Enumeration;

namespace Super.Cook;

/// <summary>What a publish copied, and what it left behind because the manifest doesn't name it.</summary>
/// <param name="Objects">The objects in the published folder: every one the manifest names.</param>
/// <param name="Bytes">Their size together.</param>
/// <param name="LeftOut">Objects in the cooked folder that no manifest entry names, such as those a cook keeps for a game still running.</param>
/// <param name="LeftOutBytes">Their size together.</param>
/// <param name="Served">The objects put in the served folder of a split publish, which a game fetches as it needs them.</param>
/// <param name="ServedBytes">Their size together.</param>
/// <param name="Packs">The pack files a packed publish wrote, in both folders, or 0 for a publish of a file per object.</param>
/// <param name="PackedBytes">Their size together, which is what the published objects take on disk once packed.</param>
public sealed record PublishResult(int Objects, long Bytes, int LeftOut, long LeftOutBytes, int Served = 0, long ServedBytes = 0, int Packs = 0, long PackedBytes = 0);

/// <summary>How a publish lays the content out.</summary>
public sealed record PublishOptions
{
    /// <summary>The most a pack file holds unless told otherwise: small enough for any host, and few enough files for a big game.</summary>
    public const long DefaultPackSize = 64L << 20;

    /// <summary>Where the objects that don't go in the page go, for a browser, or null to publish every object to one folder.</summary>
    public string? Served { get; init; }

    /// <summary>The assets that go in the page of a split publish besides the data and the sounds, as names where <c>*</c> matches anything.</summary>
    public IReadOnlyCollection<string> Page { get; init; } = [];

    /// <summary>
    /// The most bytes a pack file holds, to write the objects into deflated pack files, or null for a file per object.
    /// An object bigger than this gets a pack of its own.
    /// </summary>
    public long? PackSize { get; init; }
}

/// <summary>
/// Copies a cooked content folder to where a published game reads it: the manifest and the objects it names, and nothing
/// else. A cook keeps the objects of the manifest before for a game still loading from it, and those would otherwise ship.
/// </summary>
public static class ContentPublish
{
    /// <summary>
    /// Makes <paramref name="output"/> hold the manifest of <paramref name="cooked"/> and each object it names. Objects are
    /// hard links where the drive allows, and one already there is kept, since an object's name is the hash of its bytes.
    /// Anything else in <paramref name="output"/> is deleted, so it's a folder only this writes to.
    /// </summary>
    /// <exception cref="ContentException">The cooked folder has no manifest, or is missing an object it names.</exception>
    public static PublishResult Copy(string cooked, string output)
    {
        return Copy(cooked, output, served: null, page: []);
    }

    /// <summary>
    /// Publishes as <see cref="Copy(string, string)"/> does, but split in two when <paramref name="served"/> is given, as for
    /// a browser: <paramref name="output"/>, which goes in the page, holds the manifest, the data, the sounds and the assets
    /// <paramref name="page"/> names, and <paramref name="served"/> holds every other object, for a server to hand out as
    /// the game asks. A name in <paramref name="page"/> can hold <c>*</c>, which matches anything, slashes too. Anything
    /// else in either folder is deleted.
    /// </summary>
    /// <exception cref="ContentException">
    /// The cooked folder has no manifest, or is missing an object it names, or a name in <paramref name="page"/> matches no asset.
    /// </exception>
    public static PublishResult Copy(string cooked, string output, string? served, IReadOnlyCollection<string> page)
    {
        return Copy(cooked, output, new PublishOptions { Served = served, Page = page });
    }

    /// <summary>
    /// Publishes as <see cref="Copy(string, string, string?, IReadOnlyCollection{string})"/> does, and with
    /// <see cref="PublishOptions.PackSize"/> writes the objects into pack files in <c>packs</c> rather than a file each,
    /// with <c>packs.index</c> beside the manifest saying where each object lies. A split publish packs the page's
    /// objects and the served ones apart, and the page holds the one index of both.
    /// </summary>
    /// <exception cref="ContentException">
    /// The cooked folder has no manifest, or is missing an object it names, or a name in the page content matches no asset.
    /// </exception>
    public static PublishResult Copy(string cooked, string output, PublishOptions options)
    {
        string? served = options.Served;
        var page = options.Page;
        cooked = Path.GetFullPath(cooked);
        output = Path.GetFullPath(output);
        string manifestPath = Path.Combine(cooked, ContentManifest.FileName);
        if (!File.Exists(manifestPath))
        {
            throw new ContentException([$"{cooked} has no {ContentManifest.FileName}, so there's nothing to publish. Build the game first, so its content is cooked."]);
        }

        var manifest = ContentManifest.Parse(File.ReadAllBytes(manifestPath), manifestPath);
        var hashes = manifest.AllObjects.ToHashSet(StringComparer.Ordinal);
        var inPage = served is null ? hashes : InPage(manifest, page);
        if (options.PackSize is { } packSize)
        {
            var ordered = Ordered(manifest);
            if (ordered.Find(hash => !File.Exists(ObjectFile(cooked, hash))) is { } missing)
            {
                throw new ContentException([$"{cooked} names the object {missing} but doesn't hold it. Build the game again, so its content is cooked again."]);
            }

            var packed = Pack(new PackWriter(cooked, packSize), output, served, ordered, inPage);
            File.Copy(manifestPath, Path.Combine(output, ContentManifest.FileName), overwrite: true);
            var (unnamed, unnamedBytes) = Unnamed(cooked, hashes);
            return packed with { LeftOut = unnamed, LeftOutBytes = unnamedBytes };
        }

        var (objects, bytes) = Place(cooked, output, inPage, Path.Combine(output, ContentManifest.FileName));
        File.Copy(manifestPath, Path.Combine(output, ContentManifest.FileName), overwrite: true);

        var (servedObjects, servedBytes) = (0, 0L);
        if (served is not null)
        {
            (servedObjects, servedBytes) = Place(cooked, Path.GetFullPath(served), hashes.Except(inPage).ToHashSet(StringComparer.Ordinal), null);
        }

        var (leftOut, leftOutBytes) = Unnamed(cooked, hashes);
        return new PublishResult(objects, bytes, leftOut, leftOutBytes, servedObjects, servedBytes);
    }

    /// <summary>
    /// Every object once, in the order of the names of the assets that hold them and then the unnamed ones by hash, so
    /// the same content always packs the same way and an asset's neighbours in its folder are its neighbours in the pack.
    /// </summary>
    private static List<string> Ordered(ContentManifest manifest)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return manifest.Assets
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => pair.Value.Hash)
            .Concat(manifest.Objects)
            .Where(seen.Add)
            .ToList();
    }

    /// <summary>
    /// Packs the objects in <paramref name="inPage"/> into <paramref name="output"/> and the others into
    /// <paramref name="served"/>, writes the index of both to <paramref name="output"/>, and deletes anything else in
    /// either folder but the manifest.
    /// </summary>
    private static PublishResult Pack(PackWriter writer, string output, string? served, List<string> ordered, HashSet<string> inPage)
    {
        var here = ordered.Where(inPage.Contains).ToList();
        var (files, bytes) = writer.Write(here, output);
        string index = Path.Combine(output, PackIndex.FileName);
        var keep = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase) { index, Path.Combine(output, ContentManifest.FileName) };

        var (servedObjects, servedBytes) = (0, 0L);
        if (served is not null)
        {
            served = Path.GetFullPath(served);
            var there = ordered.Where(hash => !inPage.Contains(hash)).ToList();
            (var servedFiles, servedBytes) = writer.Write(there, served);
            servedObjects = there.Count;
            DeleteAllBut(served, new HashSet<string>(servedFiles, StringComparer.OrdinalIgnoreCase));
        }

        File.WriteAllBytes(index, writer.Index().Serialize());
        DeleteAllBut(output, keep);
        return new PublishResult(here.Count, bytes, 0, 0, servedObjects, servedBytes, writer.Packs, writer.Bytes);
    }

    /// <summary>
    /// The objects of the data and the sounds, which a game reads the moment it names them, and of the assets
    /// <paramref name="page"/> names.
    /// </summary>
    private static HashSet<string> InPage(ContentManifest manifest, IReadOnlyCollection<string> page)
    {
        var unmatched = page.Where(pattern => !manifest.Assets.Keys.Any(name => Matches(pattern, name))).ToList();
        if (unmatched.Count > 0)
        {
            throw new ContentException([.. unmatched.Select(pattern => $"The page content {pattern} names no asset in the manifest. Asset names are paths under the content folder, such as fox/fox.glb.")]);
        }

        return manifest.Assets
            .Where(pair => pair.Value.Kind is ContentKind.Data or ContentKind.Sound || page.Any(pattern => Matches(pattern, pair.Key)))
            .Select(pair => pair.Value.Hash)
            .ToHashSet(StringComparer.Ordinal);
    }

    private static bool Matches(string pattern, string name) =>
        FileSystemName.MatchesSimpleExpression(pattern.Replace('\\', '/'), name, ignoreCase: false);

    /// <summary>
    /// Makes <paramref name="output"/> hold the objects <paramref name="hashes"/> names, and <paramref name="alsoKeep"/>,
    /// and nothing else. Returns how many objects and their size.
    /// </summary>
    private static (int Objects, long Bytes) Place(string cooked, string output, HashSet<string> hashes, string? alsoKeep)
    {
        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (alsoKeep is not null)
        {
            keep.Add(alsoKeep);
        }

        long bytes = 0;
        foreach (string hash in hashes)
        {
            string from = ObjectFile(cooked, hash);
            if (!File.Exists(from))
            {
                throw new ContentException([$"{cooked} names the object {hash} but doesn't hold it. Build the game again, so its content is cooked again."]);
            }

            string to = ObjectFile(output, hash);
            bytes += Place(from, to);
            keep.Add(to);
        }

        Directory.CreateDirectory(output);
        DeleteAllBut(output, keep);
        return (hashes.Count, bytes);
    }

    /// <summary>Puts the object at <paramref name="to"/> unless it's already there, and returns its size.</summary>
    private static long Place(string from, string to)
    {
        long size = new FileInfo(from).Length;
        var there = new FileInfo(to);
        if (there.Exists && there.Length == size)
        {
            return size;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        string temp = to + "." + Guid.NewGuid().ToString("N") + ".tmp";
        if (!HardLink.TryCreate(from, temp))
        {
            File.Copy(from, temp);
        }

        File.Move(temp, to, overwrite: true);
        return size;
    }

    private static void DeleteAllBut(string folder, HashSet<string> keep)
    {
        foreach (string file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).ToList())
        {
            if (!keep.Contains(file))
            {
                File.Delete(file);
            }
        }

        // Deepest first, so a folder emptied by deleting the one inside it goes too.
        foreach (string sub in Directory.EnumerateDirectories(folder, "*", SearchOption.AllDirectories).OrderByDescending(path => path.Length).ToList())
        {
            if (!Directory.EnumerateFileSystemEntries(sub).Any())
            {
                Directory.Delete(sub);
            }
        }
    }

    /// <summary>The objects in the cooked folder the manifest doesn't name, and their size.</summary>
    private static (int Count, long Bytes) Unnamed(string cooked, HashSet<string> hashes)
    {
        string objects = Path.Combine(cooked, "objects");
        if (!Directory.Exists(objects))
        {
            return (0, 0);
        }

        int count = 0;
        long bytes = 0;
        foreach (var file in new DirectoryInfo(objects).EnumerateFiles("*", SearchOption.AllDirectories))
        {
            if (!hashes.Contains(file.Name))
            {
                count++;
                bytes += file.Length;
            }
        }

        return (count, bytes);
    }

    private static string ObjectFile(string folder, string hash)
    {
        return Path.Combine(folder, ContentManifest.ObjectPath(hash).Replace('/', Path.DirectorySeparatorChar));
    }
}
