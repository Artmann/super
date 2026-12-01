using Rendition;

namespace Super.Cook;

/// <summary>
/// Fits a texture to whole 4x4 blocks as it's block-compressed. Vulkan takes a BC texture of any size, but WebGPU refuses
/// one whose width or height isn't a multiple of 4, and then nothing that uses it draws. So a 4098x4098 texture is
/// scaled to 4096x4096: never by more than 2 pixels a side, too little to see. Only what's compressed is fitted; an
/// uncompressed texture keeps its pixels exactly.
/// </summary>
internal static class BlockSize
{
    /// <summary>
    /// <paramref name="texture"/>, an RGBA8 texture with its mips, scaled to the nearest multiple of 4 each way, or itself
    /// when it already fits. Each level is scaled from the level of the same number, or the smallest there is, so what
    /// was done to the levels, such as keeping a cut-out's coverage, carries over.
    /// </summary>
    public static TextureData Fit(TextureData texture)
    {
        var (width, height, levels) = Fitted(texture);
        if (width == texture.Width && height == texture.Height)
        {
            return texture;
        }

        var mips = new byte[levels][];
        for (int level = 0; level < mips.Length; level++)
        {
            int from = Math.Min(level, texture.Mips.Length - 1);
            mips[level] = PixelScale.Bilinear(
                texture.Mips[from],
                Math.Max(texture.Width >> from, 1),
                Math.Max(texture.Height >> from, 1),
                Math.Max(width >> level, 1),
                Math.Max(height >> level, 1));
        }

        return new TextureData { Width = width, Height = height, Kind = texture.Kind, Format = texture.Format, Mips = mips };
    }

    /// <summary>The size and number of levels <see cref="Fit"/> gives <paramref name="texture"/>.</summary>
    public static (int Width, int Height, int Levels) Fitted(TextureData texture)
    {
        int width = Nearest(texture.Width);
        int height = Nearest(texture.Height);
        return width == texture.Width && height == texture.Height
            ? (width, height, texture.Mips.Length)
            : (width, height, Levels(width, height));
    }

    /// <summary>
    /// The nearest multiple of 4 to <paramref name="size"/>, and at least 4. Halfway goes down, so 4098 is 4096, a power
    /// of two as the image's maker most likely meant.
    /// </summary>
    internal static int Nearest(int size) => Math.Max((size + 1) / 4 * 4, 4);

    /// <summary>How many levels a full mip chain of a <paramref name="width"/> by <paramref name="height"/> texture has, down to 1x1.</summary>
    private static int Levels(int width, int height)
    {
        int levels = 1;
        while (width > 1 || height > 1)
        {
            width = Math.Max(width / 2, 1);
            height = Math.Max(height / 2, 1);
            levels++;
        }

        return levels;
    }
}
