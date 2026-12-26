namespace Super.Tests;

public class GeneratedTextureFromTests
{
    private static (byte R, byte G, byte B, byte A) Pixel(GeneratedTexture texture, int x, int y)
    {
        int at = ((y * texture.Width) + x) * 4;
        return (texture.Pixels[at], texture.Pixels[at + 1], texture.Pixels[at + 2], texture.Pixels[at + 3]);
    }

    [Fact]
    public void From_writes_each_pixel_once_in_row_order()
    {
        var asked = new List<(int X, int Y)>();
        var texture = GeneratedTexture.From(3, 2, (x, y) =>
        {
            asked.Add((x, y));
            return new Color(x / 2f, y, 0.2f, 0.4f);
        });

        Assert.Equal([(0, 0), (1, 0), (2, 0), (0, 1), (1, 1), (2, 1)], asked);
        Assert.Equal((3, 2), (texture.Width, texture.Height));
        Assert.Equal((0, 0, 51, 102), Pixel(texture, 0, 0));
        Assert.Equal((128, 0, 51, 102), Pixel(texture, 1, 0));
        Assert.Equal((255, 255, 51, 102), Pixel(texture, 2, 1));
    }

    [Fact]
    public void From_keeps_numbers_past_0_and_1_inside_a_byte()
    {
        var texture = GeneratedTexture.From(1, 1, (_, _) => new Color(-3f, 7f, float.NaN, 1f));

        Assert.Equal((0, 255, 0, 255), Pixel(texture, 0, 0));
    }

    [Fact]
    public void From_refuses_a_size_below_one_pixel()
    {
        var error = Assert.Throws<ArgumentException>(() => GeneratedTexture.From(0, 4, (_, _) => Color.White));

        Assert.StartsWith("A texture can't be 0x4.", error.Message);
    }

    [Fact]
    public void A_flat_height_gives_normals_straight_up()
    {
        var texture = GeneratedTexture.NormalsFromHeights(4, 3, (_, _) => 0.7f);

        Assert.All(Enumerable.Range(0, 12), i => Assert.Equal((128, 128, 255, 255), Pixel(texture, i % 4, i / 4)));
    }

    [Fact]
    public void A_slope_in_x_tilts_the_normal_against_it()
    {
        // Heights rise one unit a pixel to the right, so the surface faces up and to the left: (-1, 0, 1) / sqrt(2).
        var texture = GeneratedTexture.NormalsFromHeights(5, 5, (x, _) => x, tiles: false);

        Assert.Equal((37, 128, 218, 255), Pixel(texture, 2, 2));
    }

    [Fact]
    public void A_slope_down_the_picture_tilts_the_normal_up_it()
    {
        // Heights rise towards the bottom rows, so the surface faces the top of the picture, where green points.
        var texture = GeneratedTexture.NormalsFromHeights(5, 5, (_, y) => y, tiles: false);

        Assert.Equal((128, 218, 218, 255), Pixel(texture, 2, 2));
    }

    [Fact]
    public void Strength_scales_the_slope()
    {
        // Half a unit a pixel at strength 4 is two across: (-2, 0, 1) / sqrt(5).
        var texture = GeneratedTexture.NormalsFromHeights(5, 5, (x, _) => x * 0.5f, strength: 4f, tiles: false);

        Assert.Equal((13, 128, 185, 255), Pixel(texture, 2, 2));
    }

    [Fact]
    public void A_tiling_map_reads_the_far_edge_at_its_near_one_and_a_plain_one_repeats_its_edge()
    {
        // One bump in the last column. Tiling, the first column sees it to its left and leans right, away from it.
        float Bump(int x, int y) => x == 3 ? 1f : 0f;
        var tiled = GeneratedTexture.NormalsFromHeights(4, 1, Bump);
        var plain = GeneratedTexture.NormalsFromHeights(4, 1, Bump, tiles: false);

        Assert.True(Pixel(tiled, 0, 0).R > 128);
        Assert.Equal((128, 128, 255, 255), Pixel(plain, 0, 0));
    }

    [Fact]
    public void A_height_is_asked_for_once_a_pixel()
    {
        int asked = 0;
        GeneratedTexture.NormalsFromHeights(8, 4, (_, _) =>
        {
            asked++;
            return 0f;
        });

        Assert.Equal(32, asked);
    }
}
