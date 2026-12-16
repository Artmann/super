namespace Super.Tests.GpuLayer;

/// <summary>The renderer's source files, for the fence tests that keep a backend's names inside it.</summary>
internal static class RenditionSources
{
    private static readonly string Root = Path.Combine(RepoRoot(), "src", "Rendition");

    // Every source file under src/Rendition, as a path from there with forward slashes.
    public static List<string> Files() =>
        Directory.EnumerateFiles(Root, "*.cs", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(Root, path).Replace('\\', '/'))
            .Where(file => !file.StartsWith("bin/", StringComparison.Ordinal) && !file.StartsWith("obj/", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToList();

    public static string Text(string file) => File.ReadAllText(Path.Combine(Root, file));

    /// <summary>Whether <paramref name="entries"/>, folders that end in a slash and files, take in <paramref name="file"/>.</summary>
    public static bool IsListed(string[] entries, string file) =>
        entries.Any(entry => entry.EndsWith('/') ? file.StartsWith(entry, StringComparison.Ordinal) : file == entry);

    private static string RepoRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "src", "Rendition", "Rendition.csproj")))
            {
                return folder.FullName;
            }
        }

        throw new DirectoryNotFoundException("No folder above the tests holds src/Rendition/Rendition.csproj.");
    }
}
