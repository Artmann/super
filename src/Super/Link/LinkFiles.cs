using System.Text;
using System.Text.Json;

namespace Super;

/// <summary>Takes in the text of scenes and prefabs that the program on the link has just saved, without waiting for a cook.</summary>
internal sealed class LinkFiles(Scenes scenes, SceneLibrary library)
{
    private const string Form = "files takes scenes and prefabs with their whole text, such as files {\"scenes/yard.scene\":\"{ \\\"entities\\\": {} }\"}.";

    /// <summary>
    /// Does a request such as <c>files {"scenes/yard.scene":"..."}</c>, and changes what's in the world to match. Returns
    /// why not, or null.
    /// </summary>
    public string? Take(string request)
    {
        try
        {
            if (request.Split(' ', 2, StringSplitOptions.TrimEntries) is not [_, { Length: > 0 } text] || Read(text) is not { Count: > 0 } files)
            {
                return Form;
            }

            if (library.Take(files) is { } problem)
            {
                return problem;
            }
        }
        catch (JsonException wrong)
        {
            return $"this is not valid JSON: {JsonProblemLog.Plain(wrong.Message)}";
        }
        catch (Exception problem)
        {
            // A cook may be replacing a file at this moment, and making a component runs the game's own code.
            return $"The files can't be read: {problem.Message}";
        }

        try
        {
            scenes.Follow(now: true);
            return null;
        }
        catch (Exception problem)
        {
            return $"The files are in, but the game's own code failed on the change: {problem.Message}";
        }
    }

    /// <summary>The files by their paths, or null when it isn't an object with a text for each.</summary>
    private static Dictionary<string, byte[]>? Read(string text)
    {
        using var json = JsonDocument.Parse(text);
        if (json.RootElement.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var file in json.RootElement.EnumerateObject())
        {
            if (file.Value.ValueKind != JsonValueKind.String)
            {
                return null;
            }

            files[file.Name] = Encoding.UTF8.GetBytes(file.Value.GetString()!);
        }

        return files;
    }
}
