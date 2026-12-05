using Rendition;

namespace Super;

/// <summary>The versions of the cooked formats this build of Super reads and its cooker writes.</summary>
public static class ContentFormats
{
    /// <summary>Every format's version in one line, which a manifest keeps as its <see cref="ContentManifest.Formats"/>.</summary>
    public static string Current { get; } = $"{CookedFormats.Stamp}, cooked texture {CookedTexture.Version}";
}
