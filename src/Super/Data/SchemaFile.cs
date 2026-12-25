using System.Text.Json;
using System.Text.Json.Nodes;

namespace Super;

/// <summary>A JSON schema as a file in <c>content/.schemas</c>, for the files of one folder of the content.</summary>
internal static class SchemaFile
{
    private const string Folder = ".schemas";

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, NewLine = "\n" };

    /// <summary>The text for a schema of a whole file: one that can have comments and name its schema.</summary>
    public static string Text(JsonObject schema)
    {
        // Comments are mistakes in .json files unless a schema says otherwise.
        schema["allowComments"] = true;
        schema["allowTrailingCommas"] = true;
        schema["properties"]!.AsObject()["$schema"] = new JsonObject { ["type"] = "string" };
        return schema.ToJsonString(Indented) + "\n";
    }

    /// <summary>
    /// Writes the schema of a folder's files, leaving the file alone if nothing changed so it doesn't show up as an edit.
    /// </summary>
    public static void Write(string root, string folder, string text)
    {
        string path = Path.Combine(root, Folder, folder.Replace('/', '-') + ".schema.json");
        if (File.Exists(path) && File.ReadAllText(path) == text)
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }
}
