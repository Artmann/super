namespace Rendition.Gpu.Tests;

public sealed class BackendPictureTests
{
    [Fact]
    public void The_same_picture_differs_by_nothing()
    {
        var picture = new BackendPicture.Image(2, 1, [10, 20, 30, 255, 200, 100, 0, 255]);

        Assert.Equal(0, BackendPicture.Difference(picture, picture));
    }

    [Fact]
    public void Black_against_white_differs_by_the_most()
    {
        var black = new BackendPicture.Image(1, 1, [0, 0, 0, 255]);
        var white = new BackendPicture.Image(1, 1, [255, 255, 255, 255]);

        Assert.Equal(255, BackendPicture.Difference(black, white));
    }

    [Fact]
    public void The_difference_is_the_mean_over_every_pixels_red_green_and_blue_and_leaves_alpha_out()
    {
        // Pixel one differs by 6 in red and 3 in blue, upwards and downwards; pixel two by 3 in green, and by 200 in alpha,
        // which doesn't count. 12 over 2 pixels of 3 channels is 2.
        var a = new BackendPicture.Image(2, 1, [16, 20, 30, 255, 0, 50, 0, 255]);
        var b = new BackendPicture.Image(2, 1, [10, 20, 33, 255, 0, 47, 0, 55]);

        Assert.Equal(2, BackendPicture.Difference(a, b));
    }

    [Fact]
    public void Without_the_corner_only_the_top_left_pixels_turn_black_and_the_picture_is_left_alone()
    {
        byte[] white = Enumerable.Repeat((byte)255, 2 * 2 * 4).ToArray();
        var picture = new BackendPicture.Image(2, 2, white);

        var cornered = picture.WithoutCorner(1, 1);

        Assert.Equal([0, 0, 0, 0, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255], cornered.Rgba);
        Assert.All(picture.Rgba, value => Assert.Equal(255, value));
    }

    [Fact]
    public void Pictures_of_different_sizes_cant_be_compared()
    {
        var wide = new BackendPicture.Image(2, 1, new byte[8]);
        var tall = new BackendPicture.Image(1, 2, new byte[8]);

        var thrown = Assert.Throws<ArgumentException>(() => BackendPicture.Difference(wide, tall));

        Assert.Equal("The pictures are 2x1 and 1x2, not the same size.", thrown.Message);
    }
}
