using BCnEncoder.Decoder;
using BCnEncoder.Shared;

namespace Rendition.Gpu.Web;

/// <summary>
/// Block-compressed textures on a GPU without WebGPU's <c>texture-compression-bc</c>, as most phones' are. Each is made in
/// a plain format that holds the same values and is unpacked as it's written, so nothing above the layer knows.
/// A texel takes 4 times the memory, or twice for the one and two channel formats, so <see cref="LeftOut"/> drops the
/// largest levels, as a phone has less memory rather than more.
/// </summary>
internal static class UnpackedBlocks
{
    // The longest side kept. A 2048 texture unpacked at 1024 takes no more memory than its blocks did.
    private const int LargestSide = 1024;

    /// <summary>
    /// WebGPU's name for the format <paramref name="format"/> is unpacked to and the bytes a texel of it takes, or null
    /// for one that isn't block compressed. Every GPU can filter them. High dynamic range goes into a shared exponent
    /// rather than half floats, which would take 8 times the memory.
    /// </summary>
    public static (string Name, int TexelSize)? For(GpuFormat format) => format switch
    {
        GpuFormat.Bc4RUnorm => ("r8unorm", 1),
        GpuFormat.Bc5RgUnorm => ("rg8unorm", 2),
        GpuFormat.Bc6hRgbUfloat => ("rgb9e5ufloat", 4),
        GpuFormat.Bc7RgbaUnorm => ("rgba8unorm", 4),
        GpuFormat.Bc7RgbaUnormSrgb => ("rgba8unorm-srgb", 4),
        _ => null,
    };

    /// <summary>
    /// How many of the largest levels of <paramref name="made"/> are left out, so its longest side is at most 1024 texels.
    /// Its smallest level always stays, so a texture without smaller levels, such as a lightmap, keeps its size.
    /// </summary>
    public static int LeftOut(in TextureDescription made)
    {
        int levels = 0;
        while (levels < made.Mips - 1 && Math.Max(made.Width, made.Height) >> levels > LargestSide)
        {
            levels++;
        }

        return levels;
    }

    /// <summary>The texels of <paramref name="blocks"/>, <paramref name="width"/> by <paramref name="rows"/>, in the format <see cref="For"/> gives.</summary>
    public static byte[] Unpack(GpuFormat format, ReadOnlySpan<byte> blocks, int width, int rows)
    {
        var decoder = new BcDecoder();
        // The browser has one thread.
        decoder.Options.IsParallel = false;
        if (format == GpuFormat.Bc6hRgbUfloat)
        {
            uint[] shared = Array.ConvertAll(decoder.DecodeRawHdr(blocks.ToArray(), width, rows, CompressionFormat.Bc6U), SharedExponent);
            return System.Runtime.InteropServices.MemoryMarshal.AsBytes(shared.AsSpan()).ToArray();
        }

        var colors = decoder.DecodeRaw(blocks.ToArray(), width, rows, format switch
        {
            GpuFormat.Bc4RUnorm => CompressionFormat.Bc4,
            GpuFormat.Bc5RgUnorm => CompressionFormat.Bc5,
            _ => CompressionFormat.Bc7,
        });
        var bytes = System.Runtime.InteropServices.MemoryMarshal.AsBytes(colors.AsSpan());
        int size = For(format)!.Value.TexelSize;
        byte[] texels = new byte[colors.Length * size];
        for (int i = 0; i < texels.Length; i++)
        {
            texels[i] = bytes[(i / size * 4) + (i % size)];
        }

        return texels;
    }

    // Nine bits a colour under one exponent of five, as WebGPU packs rgb9e5ufloat.
    private static uint SharedExponent(ColorRgbFloat color)
    {
        const float Largest = 65408f;
        float r = Math.Clamp(color.r, 0f, Largest);
        float g = Math.Clamp(color.g, 0f, Largest);
        float b = Math.Clamp(color.b, 0f, Largest);
        float max = Math.Max(r, Math.Max(g, b));
        int exponent = Math.Max(max > 0f ? MathF.ILogB(max) : -16, -16) + 16;
        if (MathF.Floor((max / MathF.ScaleB(1f, exponent - 24)) + 0.5f) > 511f)
        {
            exponent++;
        }

        float step = MathF.ScaleB(1f, exponent - 24);
        return Part(r) | (Part(g) << 9) | (Part(b) << 18) | ((uint)exponent << 27);

        uint Part(float value) => (uint)MathF.Floor((value / step) + 0.5f);
    }
}
