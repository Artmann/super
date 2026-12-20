using Rendition;

namespace Super;

/// <summary>
/// A writable texture shared by surface shaders, RGBA8 unless made otherwise. Write its pixels from the game thread,
/// or from a compute shader when it is made for that. One bound by name with <see cref="ViewShaderInputs.Texture(string, ShaderFrameTexture)"/>
/// keeps its GPU memory until <see cref="Dispose"/>.
/// </summary>
public sealed class ShaderFrameTexture : IDisposable
{
    private const int BytesPerPixel = 4;
    private int _firstRow;
    private int _rows;

    /// <summary>
    /// Makes a texture of zeros. <paramref name="format"/> is <see cref="TextureFormat.Rgba8"/>, or
    /// <see cref="TextureFormat.Rgba16f"/> for values past 1, such as light, which only compute shaders write.
    /// <paramref name="edges"/> is what surface shaders read past its edge.
    /// </summary>
    public ShaderFrameTexture(
        int width, int height, TextureKind kind = TextureKind.Linear, bool computeWritable = false,
        TextureFormat format = TextureFormat.Rgba8, TextureEdges edges = TextureEdges.Clamp)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (computeWritable && kind != TextureKind.Linear)
        {
            throw new ArgumentException("Compute textures are linear.", nameof(kind));
        }

        if (format is not (TextureFormat.Rgba8 or TextureFormat.Rgba16f))
        {
            throw new ArgumentException("A frame texture is RGBA8 or RGBA16F.", nameof(format));
        }

        if (format == TextureFormat.Rgba16f && !computeWritable)
        {
            throw new ArgumentException("Only compute shaders write an RGBA16F frame texture, so make it compute-writable.", nameof(format));
        }

        ComputeWritable = computeWritable;
        Width = width;
        Height = height;
        Kind = kind;
        Format = format;
        Edges = edges;
    }

    public int Width { get; }
    public int Height { get; }
    public TextureKind Kind { get; }
    public bool ComputeWritable { get; }
    public TextureFormat Format { get; }
    public TextureEdges Edges { get; }

    /// <summary>Whether <see cref="Dispose"/> has let go of the texture.</summary>
    public bool IsDisposed { get; private set; }

    /// <summary>Lets go of the GPU memory, at the next frame that draws.</summary>
    public void Dispose() => IsDisposed = true;

    /// <summary>The CPU's copy of the pixels, or null until the first <see cref="Write(ReadOnlySpan{byte})"/>: one only compute shaders write needs none.</summary>
    internal byte[]? Pixels { get; private set; }
    internal long Version { get; private set; }

    /// <summary>Replaces all pixels with tightly packed RGBA8 data.</summary>
    public void Write(ReadOnlySpan<byte> rgba) => Write(0, 0, Width, Height, rgba);

    /// <summary>Replaces a rectangular region from tightly packed RGBA8 data. The origin is the top left.</summary>
    public void Write(int x, int y, int width, int height, ReadOnlySpan<byte> rgba)
    {
        if (Format != TextureFormat.Rgba8)
        {
            throw new InvalidOperationException("Only compute shaders write an RGBA16F frame texture.");
        }

        if (width <= 0 || height <= 0 || x < 0 || y < 0 || x > Width - width || y > Height - height)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "The rectangle must fit inside the texture.");
        }

        int bytes = width * BytesPerPixel;
        if (rgba.Length != bytes * height)
        {
            throw new ArgumentException("The data must have four bytes per pixel.", nameof(rgba));
        }

        Pixels ??= new byte[checked(Width * Height * BytesPerPixel)];
        for (int row = 0; row < height; row++)
        {
            rgba.Slice(row * bytes, bytes).CopyTo(Pixels.AsSpan(((y + row) * Width + x) * BytesPerPixel, bytes));
        }

        (_firstRow, _rows) = (y, height);
        Version++;
    }

    internal (int FirstRow, int Rows, ReadOnlyMemory<byte> Data) ChangesSince(long version)
    {
        var (first, rows) = Version - version == 1 ? (_firstRow, _rows) : (0, Height);
        int rowBytes = Width * BytesPerPixel;
        return (first, rows, Pixels.AsMemory(first * rowBytes, rows * rowBytes));
    }
}
