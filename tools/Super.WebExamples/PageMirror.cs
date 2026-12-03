namespace Super.WebExamples;

/// <summary>Keeps a page in the gallery the same as the build it was published to.</summary>
internal static class PageMirror
{
    /// <summary>
    /// Makes <paramref name="to"/> hold what <paramref name="from"/> holds, leaving out the runtime's <c>.stamp</c>.
    /// Each file gets a second name rather than a copy, or a copy where the drive can't. A file whose size and time
    /// already match is left alone, which is nearly all of them after a small change, and a file that isn't in
    /// <paramref name="from"/> any more is deleted. Nothing writes into a published file; a new one replaces it.
    /// </summary>
    internal static void Mirror(string from, string to)
    {
        var files = Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories)
            .Select(file => (Relative: Path.GetRelativePath(from, file), File: file))
            .Where(file => file.Relative != ".stamp")
            .ToDictionary(file => file.Relative, file => file.File, StringComparer.Ordinal);
        Place(files, to, []);
    }

    /// <summary>
    /// Makes <paramref name="to"/> hold <paramref name="files"/>, each the path inside the page and the file that goes
    /// there, the way <see cref="Mirror"/> does. Every other file in the page is deleted, but for those at the paths in
    /// <paramref name="written"/>, which the caller writes itself.
    /// </summary>
    internal static void Place(IReadOnlyDictionary<string, string> files, string to, IReadOnlyCollection<string> written)
    {
        foreach (var (relative, file) in files)
        {
            var target = Path.Combine(to, relative);
            if (Same(file, target))
            {
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Delete(target);
            if (!Super.Cook.HardLink.TryCreate(file, target))
            {
                File.Copy(file, target);
            }
        }

        if (!Directory.Exists(to))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(to, "*", SearchOption.AllDirectories).ToList())
        {
            var relative = Path.GetRelativePath(to, file);
            if (!files.ContainsKey(relative) && !written.Contains(relative))
            {
                File.Delete(file);
            }
        }
    }

    private static bool Same(string file, string target)
    {
        var source = new FileInfo(file);
        var existing = new FileInfo(target);
        return existing.Exists && existing.Length == source.Length && existing.LastWriteTimeUtc == source.LastWriteTimeUtc;
    }
}
