using Rendition;

namespace Super.Cook.Tests;

public sealed class BlockSizeTests
{
    [Theory]
    [InlineData(1, 4)]
    [InlineData(3, 4)]
    [InlineData(4, 4)]
    [InlineData(5, 4)]
    [InlineData(6, 4)]
    [InlineData(7, 8)]
    [InlineData(1018, 1016)]
    [InlineData(1019, 1020)]
    [InlineData(4097, 4096)]
    [InlineData(4098, 4096)]
    [InlineData(4099, 4100)]
    public void A_size_goes_to_the_nearest_multiple_of_4_and_halfway_goes_down(int size, int fitted)
    {
        Assert.Equal(fitted, BlockSize.Nearest(size));
    }

    [Fact]
    public void A_texture_of_whole_blocks_is_left_as_it_is()
    {
        var texture = TextureData.FromPixels(8, 4, TextureKind.Color, new byte[8 * 4 * 4]);

        Assert.Same(texture, BlockSize.Fit(texture));
    }

    [Fact]
    public void A_scaled_texture_keeps_its_colours_and_its_ends_at_every_level()
    {
        // A ramp from black at the left to white at the right, 6 across and 3 down, scaled to 4x4. Alpha is a constant
        // 200. Its levels are 3x1 and 1x1, and the fitted texture's are 2x2 and 1x1.
        byte[] ramp = [0, 51, 102, 153, 204, 255];
        var texture = new TextureData
        {
            Width = 6,
            Height = 3,
            Kind = TextureKind.Linear,
            Mips = [Gray(6, 3, x => ramp[x]), Gray(3, 1, x => (byte)(x * 100)), Gray(1, 1, _ => 77)],
        };

        var fitted = BlockSize.Fit(texture);

        Assert.Equal((4, 4, TextureKind.Linear), (fitted.Width, fitted.Height, fitted.Kind));
        // Level 0 samples the source at 0.25, 1.75, 3.25 and 4.75, worked by hand: 12.75, 89.25, 165.75 and 242.25.
        AssertRows(fitted.Mips[0], 4, 4, [13, 89, 166, 242]);
        // Level 1 samples 0, 100, 200 at 0.25 and 1.75: 25 and 175.
        AssertRows(fitted.Mips[1], 2, 2, [25, 175]);
        AssertRows(fitted.Mips[2], 1, 1, [77]);
        Assert.Equal(3, fitted.Mips.Length);
    }

    [Fact]
    public void A_texture_too_small_for_one_block_grows_to_one_with_its_levels()
    {
        var texture = TextureData.FromPixels(2, 1, TextureKind.Color, [255, 0, 0, 255, 0, 0, 255, 255]);

        var fitted = BlockSize.Fit(texture);

        Assert.Equal((4, 4), (fitted.Width, fitted.Height));
        Assert.Equal([4 * 4 * 4, 2 * 2 * 4, 4], fitted.Mips.Select(mip => mip.Length));
        Assert.Equal(BlockSize.Fitted(texture), (fitted.Width, fitted.Height, fitted.Mips.Length));
    }

    private static byte[] Gray(int width, int height, Func<int, byte> valueAt)
    {
        var rgba = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int i = (y * width + x) * 4;
                rgba[i] = rgba[i + 1] = rgba[i + 2] = valueAt(x);
                rgba[i + 3] = 200;
            }
        }

        return rgba;
    }

    private static void AssertRows(byte[] rgba, int width, int height, byte[] row)
    {
        Assert.Equal(width * height * 4, rgba.Length);
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int i = (y * width + x) * 4;
                Assert.Equal((row[x], row[x], row[x], (byte)200), (rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]));
            }
        }
    }
}
