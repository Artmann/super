using System.Numerics;

namespace Rendition;

/// <summary>Game-defined inputs common to all surface shaders in a frame.</summary>
public readonly ref struct FrameShaderInputs(ReadOnlySpan<Vector4> values, ReadOnlySpan<TextureHandle?> textures, ReadOnlySpan<FrameComputeDispatch> compute = default)
{
    public const int MaxValues = 8;
    public const int MaxTextures = 4;

    /// <summary>Up to eight values. Remaining slots read zero.</summary>
    public ReadOnlySpan<Vector4> Values { get; } = values;

    /// <summary>Up to four textures. Unset slots read white.</summary>
    public ReadOnlySpan<TextureHandle?> Textures { get; } = textures;

    /// <summary>Ordered game compute passes. Headless runs and browsers skip these.</summary>
    public ReadOnlySpan<FrameComputeDispatch> Compute { get; } = compute;
}
