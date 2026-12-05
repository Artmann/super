namespace Super.Cook;

/// <summary>What a publish copied, and what it left behind because the manifest doesn't name it.</summary>
/// <param name="Objects">The objects in the published folder: every one the manifest names.</param>
/// <param name="Bytes">Their size together.</param>
/// <param name="LeftOut">Objects in the cooked folder that no manifest entry names, such as those a cook keeps for a game still running.</param>
/// <param name="LeftOutBytes">Their size together.</param>
public sealed record PublishResult(int Objects, long Bytes, int LeftOut, long LeftOutBytes);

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
        cooked = Path.GetFullPath(cooked);
        output = Path.GetFullPath(output);
        string manifestPath = Path.Combine(cooked, ContentManifest.FileName);
        if (!File.Exists(manifestPath))
        {
            throw new ContentException([$"{cooked} has no {ContentManifest.FileName}, so there's nothing to publish. Build the game first, so its content is cooked."]);
        }

        var manifest = ContentManifest.Parse(File.ReadAllBytes(manifestPath), manifestPath);
        var hashes = manifest.AllObjects.ToHashSet(StringComparer.Ordinal);
        var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.Combine(output, ContentManifest.FileName) };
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
        File.Copy(manifestPath, Path.Combine(output, ContentManifest.FileName), overwrite: true);
        DeleteAllBut(output, keep);

        var (leftOut, leftOutBytes) = Unnamed(cooked, hashes);
        return new PublishResult(hashes.Count, bytes, leftOut, leftOutBytes);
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
