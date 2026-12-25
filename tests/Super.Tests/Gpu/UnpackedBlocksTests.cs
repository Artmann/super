using System.Buffers.Binary;
using Rendition.Gpu;
using Rendition.Gpu.Web;

namespace Super.Tests.GpuLayer;

// What a GPU without block compression gets in a texture's place. Every block here is written out by hand from the
// formats' own layout, bit by bit.
public class UnpackedBlocksTests
{
    // The first texel reads the first end and the second one the other, as every index but the second is 0.
    private static readonly byte[] TwoHundredThenOneHundred = [200, 100, 0b001_000, 0, 0, 0, 0, 0];

    [Fact]
    public void One_channel_keeps_its_red_alone()
    {
        byte[] texels = UnpackedBlocks.Unpack(GpuFormat.Bc4RUnorm, TwoHundredThenOneHundred, 4, 4);

        Assert.Equal([200, 100, .. Enumerable.Repeat((byte)200, 14)], texels);
    }

    [Fact]
    public void Two_channels_lie_side_by_side()
    {
        byte[] texels = UnpackedBlocks.Unpack(GpuFormat.Bc5RgUnorm, [.. TwoHundredThenOneHundred, 50, 40, 0, 0, 0, 0, 0, 0], 4, 4);

        Assert.Equal(32, texels.Length);
        Assert.Equal([200, 50, 100, 50, 200, 50], texels[..6]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Four_channels_keep_their_order(bool color)
    {
        // Mode 6: seven bits for each end of red, green, blue and alpha, then the lowest bit of all the first end's.
        byte[] block = Bits((1 << 6, 7), (100, 7), (0, 7), (50, 7), (0, 7), (25, 7), (0, 7), (120, 7), (0, 7), (1, 1));

        byte[] texels = UnpackedBlocks.Unpack(color ? GpuFormat.Bc7RgbaUnormSrgb : GpuFormat.Bc7RgbaUnorm, block, 4, 4);

        Assert.Equal(64, texels.Length);
        Assert.Equal([201, 101, 51, 241], texels[..4]);
        Assert.Equal([201, 101, 51, 241], texels[60..]);
    }

    [Theory]
    [InlineData(495, 462, 0, 256, 128, 0, 16)] // 1 and a half: 256 and 128 steps of 1/256.
    [InlineData(528, 0, 0, 256, 0, 0, 17)] // 1.999 rounds up to 2, which needs the next exponent.
    [InlineData(1023, 0, 0, 511, 0, 0, 31)] // The brightest a half holds, 65504, is past the most this format does.
    [InlineData(0, 0, 0, 0, 0, 0, 0)]
    public void Light_goes_into_a_shared_exponent(int red, int green, int blue, uint r, uint g, uint b, uint exponent)
    {
        // Mode 11: one line between two ends, ten bits a colour.
        byte[] block = Bits((3, 5), (red, 10), (green, 10), (blue, 10));

        byte[] texels = UnpackedBlocks.Unpack(GpuFormat.Bc6hRgbUfloat, block, 4, 4);

        Assert.Equal(64, texels.Length);
        uint first = BinaryPrimitives.ReadUInt32LittleEndian(texels);
        Assert.Equal((r, g, b, exponent), (first & 511, (first >> 9) & 511, (first >> 18) & 511, first >> 27));
    }

    [Fact]
    public void A_picture_smaller_than_its_blocks_is_cropped()
    {
        Assert.Equal([200, 100], UnpackedBlocks.Unpack(GpuFormat.Bc4RUnorm, TwoHundredThenOneHundred, 2, 1));
        // Two blocks across for five texels: the fifth is the second block's first.
        Assert.Equal([200, 100, 200, 200, 7, 200, 200, 200, 200, 7],
            UnpackedBlocks.Unpack(GpuFormat.Bc4RUnorm, [.. TwoHundredThenOneHundred, 7, 7, 0, 0, 0, 0, 0, 0], 5, 2));
    }

    [Theory]
    [InlineData(2048, 2048, 12, 1)]
    [InlineData(1024, 4096, 13, 2)]
    [InlineData(1024, 1024, 11, 0)]
    [InlineData(4096, 4096, 2, 1)]
    [InlineData(4096, 4096, 1, 0)] // A lightmap page has no smaller level to fall back on.
    public void Levels_wider_or_taller_than_1024_are_left_out_while_a_smaller_one_stays(int width, int height, int mips, int leftOut)
    {
        var made = new TextureDescription(width, height, GpuFormat.Bc7RgbaUnorm, TextureUsage.Sampled) { Mips = mips };

        Assert.Equal(leftOut, UnpackedBlocks.LeftOut(made));
    }

    [Fact]
    public void Every_block_compressed_format_and_no_other_is_unpacked()
    {
        foreach (var format in Enum.GetValues<GpuFormat>())
        {
            Assert.Equal(GpuFormats.BlockRows(format) > 1, UnpackedBlocks.For(format) is not null);
        }
    }

    // A block of 16 bytes from values and how many bits each takes, lowest first.
    private static byte[] Bits(params (int Value, int Count)[] parts)
    {
        UInt128 block = 0;
        int at = 0;
        foreach (var (value, count) in parts)
        {
            block |= (UInt128)(uint)value << at;
            at += count;
        }

        byte[] bytes = new byte[16];
        BinaryPrimitives.WriteUInt128LittleEndian(bytes, block);
        return bytes;
    }
}
