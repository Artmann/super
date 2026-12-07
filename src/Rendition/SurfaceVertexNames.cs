namespace Rendition;

/// <summary>What the compiled files of a surface shader's vertex part are called.</summary>
internal static class SurfaceVertexNames
{
    public const string Plain = ".surface.vert";
    public const string Channels = ".surface.channels.vert";
    public const string Shadow = ".surface.shadow.vert";

    /// <summary>
    /// The file one kind of the vertex part came from, beside the fragment shader named <paramref name="fragment"/>,
    /// such as <c>terrain.frag</c>, for live shader reload to read again, or null when that has no name.
    /// </summary>
    public static string? For(string? fragment, string kind) => fragment is null ? null : Path.GetFileNameWithoutExtension(fragment) + kind;
}
