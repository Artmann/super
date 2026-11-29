using System.Numerics;
using System.Runtime.InteropServices;
using Rendition.Gpu;
using Silk.NET.Vulkan;

namespace Rendition.Vulkan;

/// <summary>
/// One level of an Rgba16f cube map the GPU layer made, resting ready to sample: its texture, its image, which mip and
/// that mip's size.
/// </summary>
internal readonly record struct CubeLevel(Image Image, int Mip, uint Size, TextureId Texture);

/// <summary>
/// A cube level's average, from the middles of its six faces: the 2 x 2 texels round each middle, which is what a
/// linear lookup straight at it blends. <see cref="Copy"/> copies them into a buffer the CPU reads, after the work that
/// drew the level, and <see cref="Mean"/> averages what it copied.
/// </summary>
internal static class CubeCentres
{
    // Rows are copied 256 bytes apart, as WebGPU asks of a copy of more than one row.
    private const int RowBytes = 256;

    // The bytes of one Rgba16f texel.
    private const int TexelBytes = 4 * sizeof(ushort);

    /// <summary>The bytes one level's copy takes: two rows of each of 6 faces, a row every 256 bytes.</summary>
    public const int Bytes = 6 * 2 * RowBytes;

    /// <summary>Copies the level's face middles into <paramref name="buffer"/> from <paramref name="offset"/>.</summary>
    public static void Copy(CommandList list, CubeLevel level, BufferId buffer, int offset)
    {
        int corner = (int)level.Size / 2 - 1;
        list.CopyToBuffer(new TextureCopy(level.Texture, level.Mip, corner, corner, Width: 2, Height: 2, FirstLayer: 0, Layers: 6), buffer, offset, RowBytes);
    }

    /// <summary>The mean colour of one level's copied texels, from the <see cref="Bytes"/> its copy wrote.</summary>
    public static Vector3 Mean(ReadOnlySpan<byte> copied)
    {
        var sum = Vector3.Zero;
        for (int row = 0; row < 6 * 2; row++)
        {
            var halves = MemoryMarshal.Cast<byte, Half>(copied.Slice(row * RowBytes, 2 * TexelBytes));
            for (int i = 0; i < halves.Length; i += 4)
            {
                sum += new Vector3((float)halves[i], (float)halves[i + 1], (float)halves[i + 2]);
            }
        }

        return sum / (6 * 2 * 2);
    }
}
