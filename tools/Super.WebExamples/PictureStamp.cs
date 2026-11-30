using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Super.WebExamples;

/// <summary>
/// Remembers which published page a card's picture was taken of, in a file beside it, so the picture is taken again
/// only when the page changes. A build gives the same files for the same code, so an unchanged example keeps its
/// picture and needs no desktop build.
/// </summary>
internal static partial class PictureStamp
{
    /// <summary>True when <paramref name="picture"/> is there and was taken of the page in <paramref name="page"/> as it is now.</summary>
    public static bool IsCurrent(string picture, string page) =>
        File.Exists(picture) && File.Exists(StampOf(picture)) && File.ReadAllText(StampOf(picture)) == Of(page);

    /// <summary>Notes that <paramref name="picture"/> was taken of the page in <paramref name="page"/> as it is now.</summary>
    public static void Write(string picture, string page) => File.WriteAllText(StampOf(picture), Of(page));

    /// <summary>
    /// A hash of every file in the folder, with its path in it, so a renamed file counts as a change too. Cooked
    /// content is named for the hash of what's in it, such as <c>105_717c…f155</c>, so its name stands for it and the
    /// gigabytes of it aren't read.
    /// </summary>
    internal static string Of(string folder)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var files = Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            .Select(file => (File: file, Name: Path.GetRelativePath(folder, file).Replace('\\', '/')))
            .OrderBy(file => file.Name, StringComparer.Ordinal);
        foreach (var (file, name) in files)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(name + "\n"));
            if (!NamedForItsHash().IsMatch(Path.GetFileName(file)))
            {
                hash.AppendData(File.ReadAllBytes(file));
            }
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    /// <summary>A cooked file's name: its number in the store and the SHA-256 of what's in it.</summary>
    [GeneratedRegex("^[0-9]+_[0-9a-f]{64}$")]
    private static partial Regex NamedForItsHash();

    private static string StampOf(string picture) => Path.ChangeExtension(picture, ".stamp");
}
