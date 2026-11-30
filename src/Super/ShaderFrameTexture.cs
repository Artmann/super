using Rendition;

namespace Super;

/// <summary>A writable RGBA8 texture shared by surface shaders. Write its pixels from the game thread.</summary>
public sealed class ShaderFrameTexture
{
    private const int BytesPerPixel = 4;
    private int _firstRow;
    private int _rows;

    public ShaderFrameTexture(int width, int height, TextureKind kind = TextureKind.Linear, bool computeWritable = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (computeWritable && kind != TextureKind.Linear)
        {
            throw new ArgumentException("Compute textures are linear RGBA8.", nameof(kind));
        }

        ComputeWritable = computeWritable;
        Width = width;
        Height = height;
        Kind = kind;
        Pixels = new byte[checked(width * height * BytesPerPixel)];
    }

    public int Width { get; }
    public int Height { get; }
    public TextureKind Kind { get; }
    public bool ComputeWritable { get; }
    internal byte[] Pixels { get; }
    internal long Version { get; private set; }

    /// <summary>Replaces all pixels with tightly packed RGBA8 data.</summary>
    public void Write(ReadOnlySpan<byte> rgba) => Write(0, 0, Width, Height, rgba);

    /// <summary>Replaces a rectangular region from tightly packed RGBA8 data. The origin is the top left.</summary>
    public void Write(int x, int y, int width, int height, ReadOnlySpan<byte> rgba)
    {
        if (width <= 0 || height <= 0 || x < 0 || y < 0 || x > Width - width || y > Height - height)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "The rectangle must fit inside the texture.");
        }

        int bytes = width * BytesPerPixel;
        if (rgba.Length != bytes * height)
        {
            throw new ArgumentException("The data must have four bytes per pixel.", nameof(rgba));
        }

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
