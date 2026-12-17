namespace Rendition;

/// <summary>
/// The commit that each git checkout with shader sources was on when the game started. A pull or a switch to another
/// branch changes the shaders and the C# that feeds them together, but only the shaders could be swapped into the
/// running game, so <see cref="ShaderWatch"/> stops swapping once a checkout has moved. A folder outside git never
/// counts as moved. It reads git's own files, since starting git for every shader takes far longer.
/// </summary>
internal sealed class SourceCheckouts
{
    private const string RefPrefix = "ref: ";

    private readonly (string GitFolder, string Commit)[] _started;

    private SourceCheckouts((string GitFolder, string Commit)[] started) => _started = started;

    /// <summary>Reads which commit each folder's checkout is on, once for each checkout.</summary>
    public static SourceCheckouts Read(IEnumerable<string> folders)
    {
        var gitFolders = folders.Select(GitFolder).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase);
        return new SourceCheckouts([.. gitFolders
            .Select(folder => (GitFolder: folder, Commit: Commit(folder)))
            .Where(checkout => checkout.Commit is not null)
            .Select(checkout => (checkout.GitFolder, checkout.Commit!))]);
    }

    /// <summary>Whether a checkout is on another commit than at the start, or its commit can no longer be read.</summary>
    public bool Moved() => _started.Any(checkout => Commit(checkout.GitFolder) != checkout.Commit);

    // The .git folder of the checkout a folder is in, or null outside git. A worktree has a .git file instead, which
    // says where its folder is.
    private static string? GitFolder(string folder)
    {
        for (var at = new DirectoryInfo(folder); at is not null; at = at.Parent)
        {
            string git = Path.Combine(at.FullName, ".git");
            if (Directory.Exists(git))
            {
                return git;
            }

            const string prefix = "gitdir: ";
            if (File.Exists(git) && ReadText(git) is { } text && text.StartsWith(prefix, StringComparison.Ordinal))
            {
                return Path.GetFullPath(Path.Combine(at.FullName, text[prefix.Length..].Trim()));
            }
        }

        return null;
    }

    // The commit HEAD is on, or null when there is none yet or it can't be read.
    private static string? Commit(string gitFolder)
    {
        string? head = ReadText(Path.Combine(gitFolder, "HEAD"))?.Trim();
        if (head is null || !head.StartsWith(RefPrefix, StringComparison.Ordinal))
        {
            return head;
        }

        // HEAD names a branch. A worktree keeps its branches with the main checkout's, in the folder commondir names.
        string branch = head[RefPrefix.Length..];
        string common = ReadText(Path.Combine(gitFolder, "commondir")) is { } path
            ? Path.GetFullPath(Path.Combine(gitFolder, path.Trim()))
            : gitFolder;
        return ReadText(Path.Combine(common, branch))?.Trim() ?? PackedCommit(common, branch);
    }

    // git moves branches that haven't changed for a while into one file, with a line for each: the commit, then the name.
    private static string? PackedCommit(string common, string branch) =>
        ReadText(Path.Combine(common, "packed-refs"))?
            .Split('\n', StringSplitOptions.TrimEntries)
            .FirstOrDefault(line => line.EndsWith(" " + branch, StringComparison.Ordinal))?
            .Split(' ')[0];

    private static string? ReadText(string file)
    {
        try
        {
            return File.Exists(file) ? File.ReadAllText(file) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
