using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace Super;

/// <summary>
/// Saved games: one JSON file for each slot, kept in a folder of their own. The game decides what goes in a
/// slot, so store plain objects of your own and not entities, whose ids only last for one run. A slot name
/// is made of parts joined by <c>/</c>, such as <c>characters/ada</c>, and each part after the first is a folder.
/// </summary>
public sealed class Saves
{
    private const string Extension = ".json";

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, IncludeFields = true };

    private readonly Lock _lock = new();
    private readonly TextWriter _warnings;

    /// <summary>Keeps saves in <paramref name="folder"/>. Nothing is written until the first save.</summary>
    public Saves(string folder, TextWriter? warnings = null)
    {
        Folder = Path.GetFullPath(folder);
        _warnings = warnings ?? Console.Error;
    }

    /// <summary>The folder the slots' files go in.</summary>
    public string Folder { get; }

    /// <summary>
    /// Writes <paramref name="value"/> to the slot, replacing what was there. The old file is only replaced once
    /// the new one is complete, so a crash or an error part way leaves the old save.
    /// </summary>
    [UnconditionalSuppressMessage("Trimming", "IL2026",
        Justification = "What's saved is the game's own types, and Super.targets keeps the game's assembly whole for the web.")]
    public void Write<T>(string slot, T value)
        where T : class
    {
        string path = PathFor(slot);
        string unfinished = path + ".tmp";
        lock (_lock)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            try
            {
                using (var stream = File.Create(unfinished))
                {
                    JsonSerializer.Serialize(stream, value, Json);
                    stream.Flush(flushToDisk: true); // Without this a power cut after the move can leave an empty save.
                }

                File.Move(unfinished, path, overwrite: true);
            }
            catch
            {
                File.Delete(unfinished);
                throw;
            }
        }
    }

    /// <summary>
    /// Reads the slot, or gives null when there's no save there. A file that isn't valid JSON for
    /// <typeparamref name="T"/> is kept aside as <c>.broken</c>, a warning names both files, and the result is
    /// null, so a bad file never stops the game.
    /// </summary>
    [UnconditionalSuppressMessage("Trimming", "IL2026",
        Justification = "What's saved is the game's own types, and Super.targets keeps the game's assembly whole for the web.")]
    public T? Read<T>(string slot)
        where T : class
    {
        string path = PathFor(slot);
        lock (_lock)
        {
            if (!File.Exists(path))
            {
                return null;
            }

            string? problem;
            try
            {
                using var stream = File.OpenRead(path);
                if (JsonSerializer.Deserialize<T>(stream, Json) is { } value)
                {
                    return value;
                }

                problem = "it holds null";
            }
            catch (JsonException e)
            {
                problem = e.Message;
            }

            string broken = path + ".broken";
            File.Move(path, broken, overwrite: true);
            _warnings.WriteLine($"{path} couldn't be read ({problem}). It's kept as {broken}, and the slot '{slot}' now has no save.");
            return null;
        }
    }

    /// <summary>Whether the slot has a save.</summary>
    public bool Exists(string slot) => File.Exists(PathFor(slot));

    /// <summary>Removes the slot's save. Nothing happens when there isn't one.</summary>
    public void Delete(string slot)
    {
        string path = PathFor(slot);
        lock (_lock)
        {
            File.Delete(path);
        }
    }

    /// <summary>
    /// The slots saved under a folder, such as <c>characters</c>, or all of them with no argument, as full slot names
    /// in ordinal order. Files left from a crash (<c>.tmp</c>) or kept aside (<c>.broken</c>) aren't slots.
    /// </summary>
    public IReadOnlyList<string> List(string under = "")
    {
        string start = under.Length == 0 ? Folder : Path.Combine(Folder, Path.Combine(Parts(under)));
        lock (_lock)
        {
            if (!Directory.Exists(start))
            {
                return [];
            }

            var slots = Directory.EnumerateFiles(start, "*" + Extension, SearchOption.AllDirectories)
                .Where(file => file.EndsWith(Extension, StringComparison.Ordinal))
                .Select(file => Path.GetRelativePath(Folder, file)[..^Extension.Length].Replace(Path.DirectorySeparatorChar, '/'))
                .ToList();
            slots.Sort(StringComparer.Ordinal);
            return slots;
        }
    }

    private string PathFor(string slot) => Path.Combine(Folder, Path.Combine(Parts(slot))) + Extension;

    private static string[] Parts(string slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        string[] parts = slot.Split('/');
        foreach (string part in parts)
        {
            string? problem = part.Length == 0 ? "is empty"
                : part is "." or ".." ? "can't be . or .."
                : UserData.HasUnsafeCharacter(part)
                    ? $"can't hold {UserData.NotInNamesText} or control characters"
                : null;
            if (problem is not null)
            {
                throw new ArgumentException(
                    $"The slot name '{slot}' has a part that {problem}. Name a slot with parts joined by /, such as \"characters/ada\".");
            }
        }

        return parts;
    }
}
