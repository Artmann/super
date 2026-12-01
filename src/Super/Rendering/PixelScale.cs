namespace Super;

/// <summary>
/// Scales RGBA8 pixels to another size. The cooker scales a texture to whole 4x4 blocks with it, and the game scales a
/// cooked image's decoded pixels back to the size it was drawn at.
/// </summary>
internal static class PixelScale
{
    /// <summary>
    /// <paramref name="rgba"/>, row by row, scaled to <paramref name="toWidth"/> by <paramref name="toHeight"/>. Each pixel
    /// is a bilinear mix of the four nearest in the source, by pixel centres. The same array comes back when the size
    /// doesn't change.
    /// </summary>
    public static byte[] Bilinear(byte[] rgba, int width, int height, int toWidth, int toHeight)
    {
        if (toWidth == width && toHeight == height)
        {
            return rgba;
        }

        var scaled = new byte[toWidth * toHeight * 4];
        Parallel.For(0, toHeight, y =>
        {
            var (y0, y1, ty) = Source(y, toHeight, height);
            for (int x = 0; x < toWidth; x++)
            {
                var (x0, x1, tx) = Source(x, toWidth, width);
                int to = (y * toWidth + x) * 4;
                for (int channel = 0; channel < 4; channel++)
                {
                    float top = Mix(rgba[(y0 * width + x0) * 4 + channel], rgba[(y0 * width + x1) * 4 + channel], tx);
                    float bottom = Mix(rgba[(y1 * width + x0) * 4 + channel], rgba[(y1 * width + x1) * 4 + channel], tx);
                    scaled[to + channel] = (byte)MathF.Round(Mix(top, bottom, ty));
                }
            }
        });

        return scaled;
    }

    /// <summary>The two source pixels a scaled pixel falls between, by pixel centres, and how far it is from the first.</summary>
    private static (int First, int Second, float Along) Source(int scaled, int scaledSize, int size)
    {
        float at = Math.Clamp((scaled + 0.5f) * size / scaledSize - 0.5f, 0f, size - 1);
        int first = (int)at;
        return (first, Math.Min(first + 1, size - 1), at - first);
    }

    private static float Mix(float a, float b, float t) => a + (b - a) * t;
}
