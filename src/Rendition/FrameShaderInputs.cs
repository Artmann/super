using System.Numerics;

namespace Rendition;

/// <summary>Game-defined inputs common to all surface shaders in a frame.</summary>
public readonly ref struct FrameShaderInputs(
    ReadOnlySpan<Vector4> values, ReadOnlySpan<TextureHandle?> textures, ReadOnlySpan<FrameComputeDispatch> compute = default,
    ReadOnlySpan<FrameShaderBuffer> buffers = default, ReadOnlySpan<StorageBufferHandle> readBacks = default,
    ReadOnlySpan<PlacedDraw> placed = default, ReadOnlySpan<FrameShaderImage> images = default)
{
    public const int MaxValues = 8;
    public const int MaxTextures = 4;

    /// <summary>Up to eight values. Remaining slots read zero.</summary>
    public ReadOnlySpan<Vector4> Values { get; } = values;

    /// <summary>Up to four textures. Unset slots read white.</summary>
    public ReadOnlySpan<TextureHandle?> Textures { get; } = textures;

    /// <summary>Ordered game compute passes. Headless runs and browsers skip these.</summary>
    public ReadOnlySpan<FrameComputeDispatch> Compute { get; } = compute;

    /// <summary>The storage buffers each compute pass binds, by the names its shader declares.</summary>
    public ReadOnlySpan<FrameShaderBuffer> Buffers { get; } = buffers;

    /// <summary>The textures each compute pass binds, by the names its shader declares, besides its <c>outputImage</c>.</summary>
    public ReadOnlySpan<FrameShaderImage> Images { get; } = images;

    /// <summary>
    /// Readable storage buffers to copy for the CPU after the compute passes, read with
    /// <see cref="RendererStorageBuffers.TryRead"/>. A buffer whose last read hasn't arrived yet is skipped.
    /// </summary>
    public ReadOnlySpan<StorageBufferHandle> ReadBacks { get; } = readBacks;

    /// <summary>
    /// Parts drawn where the compute passes placed them, after those passes have run. They are drawn into the picture
    /// and the sun's shadows; headless runs and browsers skip them.
    /// </summary>
    public ReadOnlySpan<PlacedDraw> Placed { get; } = placed;
}
