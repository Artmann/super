using System.Reflection;

namespace Super.Cook.Models;

/// <summary>
/// Names parts of this library's code, for the step cache's keys: each is a hash of the source files that make one
/// step's result, written into the assembly by the build. It changes when those files do, and not with the rest of the
/// model cooker, so an edit elsewhere doesn't bake every mask or unwrap every model again.
/// </summary>
internal static class SourceVersions
{
    /// <summary>The source that bakes masks: <see cref="MaskBaker"/>, <see cref="MaskDilation"/> and <see cref="Bvh"/>.</summary>
    public const string MaskBake = "MaskBakeVersion";

    /// <summary>The source that keys and keeps unwraps: <see cref="LightmapUvs"/>.</summary>
    public const string LightmapUvs = "LightmapUvsVersion";

    /// <summary>The hash the build wrote under <paramref name="name"/>. Throws when it wrote none.</summary>
    public static string Of(string name)
    {
        string? version = typeof(SourceVersions).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(attribute => attribute.Key == name)?.Value;
        if (string.IsNullOrEmpty(version))
        {
            throw new InvalidOperationException(
                $"The build wrote no '{name}' into Super.Cook.Models. Its project file's StepSourceVersions target writes them.");
        }

        return version;
    }
}
