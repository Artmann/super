using System.IO.Enumeration;
using System.Text;

namespace Super;

/// <summary>A folder to watch for saves, with or without the folders in it.</summary>
internal readonly record struct SourceFolder(string Path, bool Deep);

/// <summary>
/// Knows which files are part of the game's code, and reads them into <see cref="SourceSaves"/>. Used by one thread at
/// a time.
/// </summary>
internal sealed class SourceFiles
{
    private readonly SourceSaves _saves;
    private readonly Dictionary<string, SourceDocument> _built = new(StringComparer.OrdinalIgnoreCase);

    // Files beside the game's that it was built without, such as another program's or one the project leaves out.
    private readonly HashSet<string> _others = new(StringComparer.OrdinalIgnoreCase);

    // The project folder above a folder, once looked for. Null when there's none.
    private readonly Dictionary<string, string?> _projectOf = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _projects = new(StringComparer.OrdinalIgnoreCase);

    /// <param name="documents">What the program was built from. Those that aren't on this machine are left out.</param>
    public SourceFiles(SourceSaves saves, IEnumerable<SourceDocument> documents)
    {
        _saves = saves;
        foreach (var document in documents)
        {
            if (Path.IsPathFullyQualified(document.Path) && File.Exists(document.Path) && IsWritten(document.Path))
            {
                _built[Path.GetFullPath(document.Path)] = document;
            }
        }

        var loose = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in _built.Keys)
        {
            string folder = Path.GetDirectoryName(path)!;
            if (ProjectOf(folder) is { } project)
            {
                _projects.Add(project);
            }
            else
            {
                loose.Add(folder);
            }
        }

        Folders =
        [
            .. _projects.Where(project => !_projects.Any(other => IsInside(project, other))).Select(project => new SourceFolder(project, true)),
            .. loose.Select(folder => new SourceFolder(folder, false)),
        ];
    }

    /// <summary>The folders whose saves matter.</summary>
    public IReadOnlyList<SourceFolder> Folders { get; }

    /// <summary>The files the game was built from.</summary>
    public IReadOnlyCollection<string> Built => _built.Keys;

    /// <summary>
    /// Reads every file the game was built from, once, and returns those that couldn't be read yet. One that changed
    /// since the build counts as saved at the given time. Files that are there now but weren't built never count.
    /// </summary>
    public IReadOnlyList<string> ReadAll(long at)
    {
        foreach (var folder in Folders.Where(folder => folder.Deep))
        {
            _others.UnionWith(CodeIn(folder.Path).Where(path => !_built.ContainsKey(path)));
        }

        foreach (string path in _built.Keys)
        {
            _saves.Running(path, null);
        }

        return [.. _built.Keys.Where(path => !Read(path, at))];
    }

    /// <summary>
    /// Takes in a file saved, made, renamed or deleted at a time, when it's part of the game. False when it can't be
    /// read yet and should be tried again.
    /// </summary>
    public bool Read(string path, long at)
    {
        path = Path.GetFullPath(path);
        bool wasBuilt = _built.TryGetValue(path, out var document);
        if (!wasBuilt && !IsNew(path))
        {
            return true;
        }

        byte[] bytes;
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            bytes = new byte[file.Length];
            file.ReadExactly(bytes);
        }
        catch (Exception missing) when (missing is FileNotFoundException or DirectoryNotFoundException)
        {
            bytes = [];
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }

        ulong code = CodeText.Hash(Encoding.UTF8.GetString(bytes));
        if (wasBuilt && document!.WasBuiltFrom(bytes))
        {
            _saves.Compiled(path, code);
        }

        _saves.Saved(path, code, at);
        return true;
    }

    private bool IsNew(string path) =>
        !_others.Contains(path) && IsWritten(path) && ProjectOf(Path.GetDirectoryName(path)!) is { } project && _projects.Contains(project);

    /// <summary>Whether a person writes this file, and not a build.</summary>
    private bool IsWritten(string path)
    {
        if (!path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".material.cs", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string folder = Path.GetDirectoryName(path)!;
        return ProjectOf(folder) is not { } project || !Path.GetRelativePath(project, folder).Split('/', '\\').Any(part => IsSkipped(part));
    }

    /// <summary>Whether a folder in a project holds no code of the project: what a build writes, and tools' own folders.</summary>
    private static bool IsSkipped(ReadOnlySpan<char> folder) =>
        folder.Equals("bin", StringComparison.OrdinalIgnoreCase) || folder.Equals("obj", StringComparison.OrdinalIgnoreCase)
        || (folder.Length > 1 && folder[0] == '.');

    private static IEnumerable<string> CodeIn(string folder) =>
        new FileSystemEnumerable<string>(folder, (ref FileSystemEntry entry) => entry.ToFullPath(), new EnumerationOptions { RecurseSubdirectories = true })
        {
            ShouldIncludePredicate = (ref FileSystemEntry entry) => !entry.IsDirectory && entry.FileName.EndsWith(".cs", StringComparison.OrdinalIgnoreCase),
            ShouldRecursePredicate = (ref FileSystemEntry entry) => !IsSkipped(entry.FileName),
        };

    private string? ProjectOf(string folder)
    {
        if (_projectOf.TryGetValue(folder, out string? known))
        {
            return known;
        }

        string? project;
        if (Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*.csproj").Any())
        {
            project = folder;
        }
        else
        {
            project = Path.GetDirectoryName(folder) is { } above ? ProjectOf(above) : null;
        }

        _projectOf.Add(folder, project);
        return project;
    }

    private static bool IsInside(string folder, string other) =>
        folder.Length > other.Length && folder.StartsWith(other, StringComparison.OrdinalIgnoreCase)
        && (Path.EndsInDirectorySeparator(other) || folder[other.Length] == Path.DirectorySeparatorChar);
}
