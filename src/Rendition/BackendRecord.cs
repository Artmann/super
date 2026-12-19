using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rendition;

/// <summary>What <see cref="BackendRecord"/> says Vulkan did on a GPU.</summary>
public enum BackendState
{
    /// <summary>A run began on Vulkan and hasn't drawn for long enough yet. Left behind, it means that run crashed.</summary>
    Starting,

    /// <summary>Vulkan lost its device while the game played.</summary>
    Failed,

    /// <summary>
    /// Vulkan failed before, and a run began on Direct3D 12 and hasn't drawn for long enough yet. Left behind, it means
    /// Direct3D 12 crashed too, so <see cref="GpuBackend.Auto"/> tries Vulkan again rather than staying on a backend
    /// that doesn't work either.
    /// </summary>
    Direct3D12Starting,

    /// <summary>
    /// Direct3D 12 couldn't make a shader the game makes while it plays, such as a material graph's, so
    /// <see cref="GpuBackend.Auto"/> keeps this game on Vulkan, whichever GPU and driver it runs on.
    /// </summary>
    VulkanOnly,
}

/// <summary>
/// What <see cref="GpuBackend.Auto"/> remembers of Vulkan on this GPU and driver, kept in <see cref="FileName"/> in the
/// player's user data. While it names the GPU and driver the machine has, <c>auto</c> draws with Direct3D 12, until
/// Direct3D 12 crashes there too (<see cref="BackendState.Direct3D12Starting"/>). A player can delete it.
/// </summary>
/// <param name="GpuName">The GPU's name, as Windows gives it.</param>
/// <param name="DriverVersion">The GPU driver's version, as Windows gives it, such as <c>32.0.15.6094</c>.</param>
/// <param name="State">
/// Whether a run is starting on Vulkan, Vulkan failed, a run is starting on Direct3D 12 after that, or the game has to
/// stay on Vulkan.
/// </param>
/// <param name="Reason">Why Vulkan counts as failed, as a phrase that fits in brackets in a sentence.</param>
public sealed partial record BackendRecord(string GpuName, string DriverVersion, BackendState State, string Reason)
{
    /// <summary>The record's file in the user data folder.</summary>
    public const string FileName = "gpu-backend.json";

    /// <summary>
    /// The record in <paramref name="folder"/>, or null when there is none. A file that isn't a record is ignored, with a
    /// line to the error output saying so.
    /// </summary>
    public static BackendRecord? Read(string folder)
    {
        string path = Path.Combine(folder, FileName);
        try
        {
            string json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            return JsonSerializer.Deserialize(json, BackendRecordJson.Default.BackendRecord)
                ?? throw new JsonException("It holds null.");
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"{path} isn't a GPU backend record, so it's ignored: {e.Message}");
            return null;
        }
    }

    /// <summary>Writes the record to <paramref name="folder"/>, making the folder if needed.</summary>
    public void Write(string folder)
    {
        string path = Path.Combine(folder, FileName);
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(path, JsonSerializer.Serialize(this, BackendRecordJson.Default.BackendRecord));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Couldn't write {path}: {e.Message}");
        }
    }

    /// <summary>Deletes the record in <paramref name="folder"/>, if there is one.</summary>
    public static void Clear(string folder)
    {
        string path = Path.Combine(folder, FileName);
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Couldn't delete {path}: {e.Message}");
        }
    }

    /// <summary>Whether the record is for <paramref name="driver"/>: the same GPU name and driver version.</summary>
    internal bool IsFor(GpuDriver driver) => GpuName == driver.Name && DriverVersion == driver.Version;

    // Generated at build time, so a trimmed build keeps every field. A file missing one isn't a record.
    [JsonSourceGenerationOptions(
        WriteIndented = true,
        UseStringEnumConverter = true,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true)]
    [JsonSerializable(typeof(BackendRecord))]
    private sealed partial class BackendRecordJson : JsonSerializerContext;
}

/// <summary>A GPU's name and its driver's version, which a <see cref="BackendRecord"/> is kept for.</summary>
internal readonly record struct GpuDriver(string Name, string Version);
