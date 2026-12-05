namespace Rendition;

/// <summary>
/// The versions of the cooked formats this build reads, as one stamp. Content cooked by a build with another stamp may
/// hold files these readers can't read, so content a game mounts at runtime must carry the same stamp.
/// </summary>
public static class CookedFormats
{
    /// <summary>Each format and its version, such as <c>model 16</c>, in a fixed order.</summary>
    public static string Stamp { get; } =
        $"model {ModelFile.Version}, texture {TextureData.Version}, sky {SkyImageData.Version}, lut {ColorLutData.Version}, bake {LightBakeFile.Version}";
}
