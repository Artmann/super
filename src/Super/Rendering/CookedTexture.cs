using System.Buffers.Binary;
using BCnEncoder.Decoder;
using BCnEncoder.Shared;
using Rendition;

namespace Super;

/// <summary>
/// A texture as the cooker stores it: a small header, then its levels. Everything is little-endian: magic "STEX",
/// version, width, height, kind, a normal-map byte, the <see cref="TextureFormat"/>, the number of levels, for a texture
/// scaled to whole blocks the width and height of the image it was cooked from, then each level's bytes, largest first, each as
/// <see cref="TextureData.LevelSize"/> says. An RGBA8 texture has one level, the full-size pixels, and the game builds
/// its mips as it loads it. A block-compressed one has its whole mip chain, made when it was cooked, since the game
/// can't filter blocks.
/// </summary>
internal sealed record CookedTexture(int Width, int Height, TextureKind Kind, bool NormalMap, TextureFormat Format, byte[][] Mips)
{
    private const uint Magic = 0x58455453;

    // 2: the format and every level, so a texture can be cooked block-compressed with its mips. One more says it's
    // sampled nearest. Two more says the header goes on with the size of the image it was cooked from, which only a
    // texture scaled to whole blocks writes, so every other texture's bytes stay as they were.
    internal const int Version = 2;
    private const int NearestVersion = 1;
    private const int SourceSizeVersion = 2;
    private const byte NearestFlag = 2;

    public TextureFilter Filter { get; init; }

    /// <summary>
    /// The width of the image it was cooked from, which an interface image is laid out by. It's <see cref="Width"/>
    /// unless the texture was compressed and scaled to whole 4 by 4 blocks.
    /// </summary>
    public int SourceWidth { get; init; } = Width;

    /// <summary>The height of the image it was cooked from, as <see cref="SourceWidth"/>.</summary>
    public int SourceHeight { get; init; } = Height;

    private const int HeaderSize = 4 + 4 + 4 + 4 + 4 + 1 + 4 + 4;
    private const int SourceSizeBytes = 4 + 4;

    private bool Scaled => SourceWidth != Width || SourceHeight != Height;

    /// <summary>What the header says: the size of level 0, the size of the source image, and where the levels start.</summary>
    private readonly record struct Header(int Width, int Height, int SourceWidth, int SourceHeight, int Size);

    /// <summary>An uncompressed texture: its full-size RGBA8 pixels, rows from the top.</summary>
    public CookedTexture(int width, int height, TextureKind kind, bool normalMap, byte[] pixels)
        : this(width, height, kind, normalMap, TextureFormat.Rgba8, [pixels])
    {
    }

    /// <summary>A texture the cooker built the mips of, such as a block-compressed one.</summary>
    public static CookedTexture From(TextureData texture, bool normalMap) =>
        new(texture.Width, texture.Height, texture.Kind, normalMap, texture.Format, texture.Mips) { Filter = texture.Filter };

    public byte[] Write()
    {
        int headerSize = Scaled ? HeaderSize + SourceSizeBytes : HeaderSize;
        byte[] bytes = new byte[headerSize + Mips.Sum(mip => mip.Length)];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, Magic);
        int version = Version + (Filter == TextureFilter.Nearest ? NearestVersion : 0) + (Scaled ? SourceSizeVersion : 0);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), version);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8), Width);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(12), Height);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16), (int)Kind);
        bytes[20] = (byte)((NormalMap ? 1 : 0) | (Filter == TextureFilter.Nearest ? NearestFlag : 0));
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(21), (int)Format);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(25), Mips.Length);
        if (Scaled)
        {
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(HeaderSize), SourceWidth);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(HeaderSize + 4), SourceHeight);
        }

        int at = headerSize;
        foreach (byte[] mip in Mips)
        {
            mip.CopyTo(bytes, at);
            at += mip.Length;
        }

        return bytes;
    }

    public static CookedTexture Read(byte[] bytes, string name)
    {
        var header = ReadHeader(bytes, name);
        var kind = (TextureKind)BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(16));
        var format = (TextureFormat)BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(21));
        var mips = new byte[BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(25))][];
        int at = header.Size;
        for (int level = 0; level < mips.Length; level++)
        {
            int size = TextureData.LevelSize(format, Math.Max(header.Width >> level, 1), Math.Max(header.Height >> level, 1));
            mips[level] = bytes[at..(at + size)];
            at += size;
        }

        return new CookedTexture(header.Width, header.Height, kind, (bytes[20] & 1) != 0, format, mips)
        {
            Filter = (bytes[20] & NearestFlag) != 0 ? TextureFilter.Nearest : TextureFilter.Linear,
            SourceWidth = header.SourceWidth,
            SourceHeight = header.SourceHeight,
        };
    }

    /// <summary>
    /// The size of the image it was cooked from, read from the header alone, after checking the whole file is a
    /// current cooked texture. An interface image is laid out by it, so a compressed one scaled to whole blocks keeps
    /// its size on screen.
    /// </summary>
    public static (int Width, int Height) ReadSourceSize(byte[] bytes, string name)
    {
        var header = ReadHeader(bytes, name);
        return (header.SourceWidth, header.SourceHeight);
    }

    // The header, after checking the magic, the version, the sizes and that the levels fill exactly the bytes after it.
    private static Header ReadHeader(byte[] bytes, string name)
    {
        int size = HeaderSizeOf(bytes);
        if (size == 0 || bytes.Length < size)
        {
            throw Stale(name);
        }

        bool sourceSize = size > HeaderSize;
        int width = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(8));
        int height = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(12));
        var format = (TextureFormat)BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(21));
        int levels = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(25));
        int sourceWidth = sourceSize ? BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(HeaderSize)) : width;
        int sourceHeight = sourceSize ? BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(HeaderSize + 4)) : height;
        if (sourceWidth < 1 || sourceHeight < 1 || !LevelsFit(width, height, format, levels, bytes.Length - size))
        {
            throw Stale(name);
        }

        return new Header(width, height, sourceWidth, sourceHeight, size);
    }

    // How long the header is by its version, or 0 when the bytes don't start with the magic and a current version.
    private static int HeaderSizeOf(byte[] bytes)
    {
        if (bytes.Length < HeaderSize || BinaryPrimitives.ReadUInt32LittleEndian(bytes) != Magic)
        {
            return 0;
        }

        int version = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4)) - Version;
        if (version is < 0 or > NearestVersion + SourceSizeVersion)
        {
            return 0;
        }

        return (version & SourceSizeVersion) != 0 ? HeaderSize + SourceSizeBytes : HeaderSize;
    }

    // Whether the header's size, format and level count make sense and come to exactly the bytes after the header.
    // Half floats are only for a lightmap straight from the baker; a cook never writes them.
    private static bool LevelsFit(int width, int height, TextureFormat format, int levels, int levelBytes) =>
        width >= 1 && height >= 1 && Enum.IsDefined(format) && format != TextureFormat.Rgba16f
        && levels == (format == TextureFormat.Rgba8 ? 1 : LevelCount(width, height))
        && Length(format, width, height, levels) == levelBytes;

    /// <summary>
    /// The texture as the renderer takes it, with its whole mip chain: an RGBA8 one's are built
    /// here, a normal map's normals brought back to unit length, and a compressed one's are read as they are.
    /// </summary>
    public TextureData ToTextureData() => Format == TextureFormat.Rgba8 && Filter == TextureFilter.Linear
        ? TextureData.FromPixels(Width, Height, Kind, Mips[0], NormalMap)
        : new TextureData { Width = Width, Height = Height, Kind = Kind, Format = Format, Filter = Filter, Mips = Mips };

    /// <summary>
    /// The full-size level as RGBA8 pixels, rows from the top, at the size of the image it was cooked from. A compressed
    /// texture is decoded, so its pixels are close to the ones it was cooked from, not the same, and one scaled to whole
    /// blocks is scaled back. A BC4 texture's red is copied to green and blue, and a normal map's blue is rebuilt from
    /// red and green, as the shaders rebuild it.
    /// </summary>
    public byte[] DecodePixels()
    {
        if (Format == TextureFormat.Rgba8)
        {
            return Mips[0];
        }

        if (Format == TextureFormat.Bc6h)
        {
            throw new NotSupportedException("A BC6H texture holds light brighter than RGBA8 can show, so it can't be decoded to RGBA8 pixels.");
        }

        var colors = new BcDecoder().DecodeRaw(Mips[0], Width, Height, Format switch
        {
            TextureFormat.Bc7 => CompressionFormat.Bc7,
            TextureFormat.Bc5 => CompressionFormat.Bc5,
            _ => CompressionFormat.Bc4,
        });

        byte[] pixels = new byte[Width * Height * 4];
        for (int i = 0; i < colors.Length; i++)
        {
            WritePixel(colors[i], pixels.AsSpan(i * 4, 4));
        }

        return PixelScale.Bilinear(pixels, Width, Height, SourceWidth, SourceHeight);
    }

    // One decoded pixel as RGBA8: BC4's red in all three colours, a BC5 normal map's blue rebuilt, opaque but for BC7.
    private void WritePixel(ColorRgba32 color, Span<byte> pixel)
    {
        pixel[0] = color.r;
        pixel[1] = Format == TextureFormat.Bc4 ? color.r : color.g;
        pixel[2] = Format switch
        {
            TextureFormat.Bc4 => color.r,
            TextureFormat.Bc5 => NormalMap ? NormalZ(color.r, color.g) : (byte)0,
            _ => color.b,
        };
        pixel[3] = Format == TextureFormat.Bc7 ? color.a : (byte)255;
    }

    // The third axis of a unit normal stored as bytes, from the other two.
    private static byte NormalZ(byte red, byte green)
    {
        float x = red / 255f * 2f - 1f;
        float y = green / 255f * 2f - 1f;
        float z = MathF.Sqrt(MathF.Max(0f, 1f - x * x - y * y));
        return (byte)MathF.Round((z * 0.5f + 0.5f) * 255f);
    }

    private static int LevelCount(int width, int height) => 32 - int.LeadingZeroCount(Math.Max(width, height));

    private static long Length(TextureFormat format, int width, int height, int levels)
    {
        long length = 0;
        for (int level = 0; level < levels; level++)
        {
            length += TextureData.LevelSize(format, Math.Max(width >> level, 1), Math.Max(height >> level, 1));
        }

        return length;
    }

    private static ContentException Stale(string name)
    {
        return new ContentException([$"{name} is not a current cooked texture. Cook again."]);
    }
}
