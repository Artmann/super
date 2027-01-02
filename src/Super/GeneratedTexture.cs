using System.Numerics;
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
    /// Whether the content forgets the pixels once they're on the GPU, so a big picture isn't kept in memory twice. It
    /// draws as before. It can't become a layer of a texture array afterwards, and nothing drawn static can use it,
    /// since a bake is found by the pixels it was made with. Off by default.
    /// </summary>
    public bool FreeAfterUpload { get; init; }

    /// <summary>
    /// A picture worked out a pixel at a time: <paramref name="pixel"/> is asked once for each column and row, row by
    /// row from the top left, so a function that draws random numbers gets them in a fixed order. Each of the colour's
    /// four numbers is kept as it is, from 0 to 1 as a byte from 0 to 255, so what they mean is up to the
    /// <see cref="TextureKind"/> the texture is made with.
    /// </summary>
    public static GeneratedTexture From(int width, int height, Func<int, int, Color> pixel)
    {
        ArgumentNullException.ThrowIfNull(pixel);
        var pixels = new byte[Bytes(width, height)];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                var color = pixel(x, y);
                int at = ((y * width) + x) * 4;
                pixels[at] = Byte(color.R);
                pixels[at + 1] = Byte(color.G);
                pixels[at + 2] = Byte(color.B);
                pixels[at + 3] = Byte(color.A);
            }
        }

        return new GeneratedTexture(width, height, pixels);
    }

    /// <summary>
    /// The normal map of a height field: <paramref name="heightAt"/> is asked once for each column and row, and each
    /// pixel leans away from the way the heights rise round it. <paramref name="strength"/> is how many pixels
    /// across one unit of height rises, so a field from 0 to 1 that stands 2 cm high on a texture of 1 cm pixels
    /// takes 2. Green points up the picture, as in the models Super cooks. With <paramref name="tiles"/> the
    /// heights wrap at the edges, so the map repeats without a seam; without, the edge pixels repeat.
    /// </summary>
    public static GeneratedTexture NormalsFromHeights(int width, int height, Func<int, int, float> heightAt, float strength = 1f, bool tiles = true)
    {
        ArgumentNullException.ThrowIfNull(heightAt);
        if (!float.IsFinite(strength))
        {
            throw new ArgumentOutOfRangeException(nameof(strength), strength, "A normal map's strength must be a finite number.");
        }

        var heights = new float[Bytes(width, height) / 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                heights[(y * width) + x] = heightAt(x, y);
            }
        }

        int Wrap(int at, int size) => tiles ? (at + size) % size : Math.Clamp(at, 0, size - 1);
        return From(width, height, (x, y) =>
        {
            float right = heights[(y * width) + Wrap(x + 1, width)] - heights[(y * width) + Wrap(x - 1, width)];
            float down = heights[(Wrap(y + 1, height) * width) + x] - heights[(Wrap(y - 1, height) * width) + x];
            var normal = Vector3.Normalize(new Vector3(-right * 0.5f * strength, down * 0.5f * strength, 1f));
            return new Color((normal.X * 0.5f) + 0.5f, (normal.Y * 0.5f) + 0.5f, (normal.Z * 0.5f) + 0.5f);
        });
    }

    private static int Bytes(int width, int height)
    {
        if (width < 1 || height < 1 || (long)width * height * 4 > Array.MaxLength)
        {
            throw new ArgumentException($"A texture can't be {width}x{height}.", nameof(width));
        }

        return width * height * 4;
    }

    private static byte Byte(float value) => (byte)MathF.Round(Math.Clamp(value, 0f, 1f) * 255f);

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
