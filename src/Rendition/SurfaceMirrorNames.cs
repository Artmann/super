namespace Rendition;

/// <summary>What the compiled file of a surface shader's mirror part is called, the shader built with SURFACE_MIRROR.</summary>
internal static class SurfaceMirrorNames
{
    public const string Suffix = ".mirror.frag";

    /// <summary>
    /// The mirror part's file beside the fragment shader named <paramref name="fragment"/>, such as <c>terrain.frag</c>,
    /// for live shader reload to read again, or null when that has no name.
    /// </summary>
    public static string? For(string? fragment) => fragment is null ? null : Path.GetFileNameWithoutExtension(fragment) + Suffix;
}
