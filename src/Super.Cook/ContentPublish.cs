using System.IO.Enumeration;

namespace Super.Cook;

/// <summary>What a publish copied, and what it left behind because the manifest doesn't name it.</summary>
/// <param name="Objects">The objects in the published folder: every one the manifest names.</param>
/// <param name="Bytes">Their size together.</param>
/// <param name="LeftOut">Objects in the cooked folder that no manifest entry names, such as those a cook keeps for a game still running.</param>
/// <param name="LeftOutBytes">Their size together.</param>
/// <param name="Served">The objects put in the served folder of a split publish, which a game fetches as it needs them.</param>
/// <param name="ServedBytes">Their size together.</param>
public sealed record PublishResult(int Objects, long Bytes, int LeftOut, long LeftOutBytes, int Served = 0, long ServedBytes = 0);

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
