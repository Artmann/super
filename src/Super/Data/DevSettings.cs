using System.Text.Json;
using System.Text.Json.Serialization;

namespace Super;

/// <summary>
/// <c>content.dev.json</c>, which the build writes beside the cooked content. A game that finds it is
/// running from source, and knows where the sources are and which tool cooks them. It's never published.
/// </summary>
/// <param name="Roots">The full path of every content root.</param>
/// <param name="Tool">The full path of <c>super-cook.dll</c>, run with <c>dotnet</c>.</param>
/// <param name="Target">The platform the content was cooked for, such as <c>desktop</c>.</param>
/// <param name="Only">The globs that pick what's cooked from a root, by its full path. A root that isn't here is cooked whole.</param>
public sealed partial record DevSettings(string[] Roots, string Tool, string Target, Dictionary<string, string[]>? Only = null)
{
    public const string FileName = "content.dev.json";

    /// <summary>Reads the file, or returns null when there isn't one.</summary>
    /// <exception cref="ContentException">The file is there but isn't valid.</exception>
    public static DevSettings? Read(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        DevSettings? settings;
        try
        {
            settings = JsonSerializer.Deserialize(File.ReadAllBytes(path), Json.Default.DevSettings);
        }
        catch (JsonException exception)
        {
            throw new ContentException([$"{path}: {exception.Message}"]);
        }

        if (settings is null || settings.Roots is null || string.IsNullOrEmpty(settings.Tool) || string.IsNullOrEmpty(settings.Target))
        {
            throw new ContentException([$"{path}: needs \"roots\", \"tool\" and \"target\". Building the game writes it again."]);
        }

        return settings;
    }

    public void Write(string path)
    {
        string? folder = Path.GetDirectoryName(Path.GetFullPath(path));
        if (folder is not null)
        {
            Directory.CreateDirectory(folder);
        }

        File.WriteAllBytes(path, JsonSerializer.SerializeToUtf8Bytes(this, Json.Default.DevSettings));
    }

    /// <summary>Reads and writes the settings without reflection, so the trimmer keeps what it needs.</summary>
    [JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true, NewLine = "\n")]
    [JsonSerializable(typeof(DevSettings))]
    internal sealed partial class Json : JsonSerializerContext;
}
