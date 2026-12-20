namespace Rendition;

public readonly record struct MeshHandle(int Index);

public readonly record struct TextureHandle(int Index);

/// <summary>A stack of same-sized images that shaders index by layer.</summary>
public readonly record struct TextureArrayHandle(int Index);

/// <summary>A photographed sky made by <see cref="Renderer.CreateSkyImage"/>.</summary>
public readonly record struct SkyImageHandle(int Index);

public readonly record struct MaterialHandle(int Index);

public readonly record struct SurfaceShaderHandle(int Index)
{
    /// <summary>Whether the shader is drawn in the transparent pass.</summary>
    public bool Transparent { get; init; }

    /// <summary>
    /// Whether the shader reads a mesh's channels, by including channels.glsl. Every mesh drawn with it must then be
    /// made with channels; one without is a caller mistake that isn't checked.
    /// </summary>
    public bool ReadsChannels { get; init; }

    /// <summary>Whether the shader has a vertex part of its own, a <see cref="SurfaceVertexCode"/>.</summary>
    public bool MovesVertices { get; init; }

    /// <summary>
    /// Whether the shader has a shadow part, the shader built with <c>SURFACE_SHADOW</c>, so the pixels it discards cast
    /// no shadow.
    /// </summary>
    public bool CutsShadows { get; init; }
}

/// <summary>
/// The compiled vertex part of a surface shader, which moves its vertices. Shaders.targets compiles
/// <c>Shaders/name.surface.vert</c>, which includes surface_vertex.glsl, into the three: <c>name.surface.vert</c>,
/// <c>name.surface.channels.vert</c> for meshes with channels and <c>name.surface.shadow.vert</c> for the shadow maps.
/// </summary>
public sealed record SurfaceVertexCode(byte[] Plain, byte[] Channels, byte[] Shadow);

public readonly record struct ReflectionProbeHandle(int Index);

/// <summary>Bounds and simpler versions for a <see cref="DrawItem"/>. The default stands for none.</summary>
public readonly record struct DetailHandle(int Index);

/// <summary>What a texture reads past its edge, chosen once when it's created.</summary>
public enum TextureEdges
{
    /// <summary>The texture tiles, so the far edge shows. Most textures want this.</summary>
    Repeat,

    /// <summary>The edge texel carries on, for atlases whose far edge belongs to another island.</summary>
    Clamp,
}
