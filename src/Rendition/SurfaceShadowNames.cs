namespace Rendition;

/// <summary>What the compiled file of a surface shader's shadow part is called, the shader built with SURFACE_SHADOW.</summary>
internal static class SurfaceShadowNames
{
    public const string Suffix = ".shadow.frag";

    /// <summary>
    /// The shadow part's file beside the fragment shader named <paramref name="fragment"/>, such as <c>leaves.frag</c>,
    /// for live shader reload to read again, or null when that has no name.
    /// </summary>
    public static string? For(string? fragment) => fragment is null ? null : Path.GetFileNameWithoutExtension(fragment) + Suffix;
}
