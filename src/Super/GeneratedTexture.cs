using Rendition;
using StbImageSharp;

namespace Super;

/// <summary>
/// A picture made by code or read while the game runs, as RGBA bytes row by row. Hand it to
/// <see cref="Content.Texture(GeneratedTexture, TextureKind, bool)"/> to draw with it.
/// </summary>
public sealed record GeneratedTexture
{
    /// <summary>A square picture, <paramref name="size"/> pixels across.</summary>
    public GeneratedTexture(int size, byte[] pixels) : this(size, size, pixels)
    {
    }

    /// <summary>
    /// A picture of any size. A size below one pixel, or pixels that aren't four bytes for each,
    /// stop here with an <see cref="ArgumentException"/>.
    /// </summary>
    public GeneratedTexture(int width, int height, byte[] pixels)
    {
        if (width < 1 || height < 1)
        {
            throw new ArgumentException($"A texture can't be {width}x{height}.", nameof(width));
        }

        if (pixels.Length != (long)width * height * 4)
        {
            throw new ArgumentException($"A {width}x{height} texture needs {(long)width * height * 4} bytes, not {pixels.Length}.", nameof(pixels));
        }

        Width = width;
        Height = height;
        Pixels = pixels;
    }

    /// <summary>How many pixels across.</summary>
    public int Width { get; }

    /// <summary>How many pixels down.</summary>
    public int Height { get; }

    /// <summary>Red, green, blue and alpha for each pixel, row by row.</summary>
    public byte[] Pixels { get; }

    /// <summary>Use nearest sampling to preserve the authored pixels without generating mips.</summary>
    public TextureFilter Filter { get; init; }

    /// <summary>
    /// The widest or tallest picture <see cref="Decode"/> reads. A few bytes of a file can claim a
    /// picture far too big for memory, so the size in its header is checked before it's decoded.
    /// </summary>
    public const int MaxDecodedSide = 8192;

    /// <summary>
    /// Decodes the bytes of a PNG, JPEG, BMP or TGA file, such as a picture a player added. The
    /// name is only for errors. Bytes that aren't one of those stop here with a
    /// <see cref="ContentException"/> naming it.
    /// </summary>
    public static GeneratedTexture Decode(byte[] bytes, string name)
    {
        if (ImageInfo.FromStream(new MemoryStream(bytes)) is not { } header)
        {
            throw new ContentException([$"{name} isn't a picture this can read. Use PNG, JPEG, BMP or TGA."]);
        }

        if (header.Width > MaxDecodedSide || header.Height > MaxDecodedSide)
        {
            throw new ContentException([$"{name} is {header.Width}x{header.Height}, and pictures are read up to {MaxDecodedSide} pixels a side."]);
        }

        ImageResult image;
        try
        {
            image = ImageResult.FromMemory(bytes, ColorComponents.RedGreenBlueAlpha);
        }
        catch (Exception e)
        {
            throw new ContentException([$"{name} isn't a picture this can read: {e.Message}"]);
        }

        return new GeneratedTexture(image.Width, image.Height, image.Data);
    }

    /// <summary>
    /// Reads a PNG, JPEG, BMP or TGA file from disk, as <see cref="Decode"/> does. A file that
    /// can't be read stops here with a <see cref="ContentException"/> naming it.
    /// </summary>
    public static GeneratedTexture Read(string path) => Decode(LooseFiles.Read(path), path);
}
