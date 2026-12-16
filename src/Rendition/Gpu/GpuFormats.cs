namespace Rendition.Gpu;

/// <summary>
/// How many bytes the layer's formats take, and how a picture read back becomes RGBA, which every backend does the
/// same way.
/// </summary>
internal static class GpuFormats
{
    /// <summary>How many rows a block of <paramref name="format"/> holds: 4 for a block-compressed one, 1 otherwise.</summary>
    public static int BlockRows(GpuFormat format) => format switch
    {
        GpuFormat.Bc4RUnorm or GpuFormat.Bc5RgUnorm or GpuFormat.Bc6hRgbUfloat or GpuFormat.Bc7RgbaUnorm or GpuFormat.Bc7RgbaUnormSrgb => 4,
        _ => 1,
    };

    /// <summary>The bytes of <paramref name="rows"/> rows <paramref name="width"/> texels wide, rounded up to whole blocks.</summary>
    public static int Size(GpuFormat format, int width, int rows)
    {
        int blocks = (width + 3) / 4 * ((rows + 3) / 4);
        return format switch
        {
            GpuFormat.R8Unorm => width * rows,
            GpuFormat.Rgba16Float => width * rows * 8,
            GpuFormat.Rgba32Float => width * rows * 16,
            GpuFormat.Bc4RUnorm => blocks * 8,
            GpuFormat.Bc5RgUnorm or GpuFormat.Bc6hRgbUfloat or GpuFormat.Bc7RgbaUnorm or GpuFormat.Bc7RgbaUnormSrgb => blocks * 16,
            GpuFormat.None => throw new ArgumentException("A texture has a format.", nameof(format)),
            _ => width * rows * 4,
        };
    }

    /// <summary>
    /// The picture as RGBA, opaque, from an image of <paramref name="format"/>: a BGRA one has its red and blue swapped.
    /// </summary>
    public static byte[] ToRgba(ReadOnlySpan<byte> image, GpuFormat format)
    {
        var pixels = image.ToArray();
        bool bgra = format is GpuFormat.Bgra8UnormSrgb or GpuFormat.Bgra8Unorm;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            if (bgra)
            {
                (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);
            }

            pixels[i + 3] = 255;
        }

        return pixels;
    }
}
