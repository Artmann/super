using System.ComponentModel;
using System.Diagnostics;

namespace Rendition;

/// <summary>
/// The commit that each git checkout with shader sources was on when the game started. A pull or a switch to another
/// branch changes the shaders and the C# that feeds them together, but only the shaders could be swapped into the
/// running game, so <see cref="ShaderWatch"/> stops swapping once a checkout has moved. A folder outside git, or a
/// machine without git, never counts as moved.
/// </summary>
internal sealed class SourceCheckouts
{
    private readonly (string Folder, string Commit)[] _started;

    private SourceCheckouts((string Folder, string Commit)[] started) => _started = started;

    /// <summary>Asks git which commit each folder's checkout is on, once for each checkout.</summary>
    public static SourceCheckouts Read(IEnumerable<string> folders)
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var started = new List<(string Folder, string Commit)>();
        foreach (string folder in folders)
        {
            // rev-parse prints its answers in the order asked: the checkout's top folder, then the commit.
            if (Git(folder, "--show-toplevel", "HEAD") is [string root, string commit] && roots.Add(root))
            {
                started.Add((folder, commit));
            }
        }

        return new SourceCheckouts([.. started]);
    }

    /// <summary>Whether a checkout is on another commit than at the start, or git can no longer say.</summary>
    public bool Moved() => _started.Any(checkout => Git(checkout.Folder, "HEAD") is not [string commit] || commit != checkout.Commit);

    // Runs git rev-parse in a folder and returns the lines it printed, or null when it failed or there is no git.
    private static string[]? Git(string folder, params ReadOnlySpan<string> arguments)
    {
        var start = new ProcessStartInfo("git")
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add("-C");
        start.ArgumentList.Add(folder);
        start.ArgumentList.Add("rev-parse");
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        try
        {
            using var git = Process.Start(start)!;
            var error = git.StandardError.ReadToEndAsync();
            string output = git.StandardOutput.ReadToEnd();
            git.WaitForExit();
            error.Wait();
            return git.ExitCode == 0 ? output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) : null;
        }
        catch (Exception e) when (e is Win32Exception or IOException)
        {
            return null;
        }
    }
}
