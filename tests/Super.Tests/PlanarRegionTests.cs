using System.Numerics;
using Rendition;

namespace Super.Tests;

/// <summary>
/// A planar capture's region: the pixels of the picture it covers, and how it culls through the mirror, whose picture
/// is the screen turned left for right.
/// </summary>
public class PlanarRegionTests
{
    [Fact]
    public void A_region_covers_the_pixels_it_touches_rounded_outwards()
    {
        // 0.1 to 0.355 of 100 pixels is 10 to 35.5, so 10 to 36; 0.255 to 0.5 of 50 is 12.75 to 25, so 12 to 25.
        Assert.Equal((10, 12, 26, 13), new PlanarRegion(0.1f, 0.255f, 0.255f, 0.245f).Pixels(100, 50));
    }

    [Fact]
    public void A_region_thinner_than_a_pixel_still_covers_one()
    {
        Assert.Equal((99, 49, 1, 1), new PlanarRegion(0.999f, 0.999f, 0.0001f, 0.0001f).Pixels(100, 50));
    }

    [Fact]
    public void A_region_on_the_right_of_the_screen_lies_on_the_left_of_the_mirrors_picture()
    {
        Assert.Equal(new PlanarRegion(0.25f, 0.5f, 0.25f, 0.5f), new PlanarRegion(0.5f, 0.5f, 0.25f, 0.5f).Mirrored);
    }

    [Fact]
    public void The_crop_stretches_the_region_over_the_whole_of_clip_space()
    {
        // The top left quarter of the picture: x and y from -1 to 0 in clip space, y counting down.
        var crop = new PlanarRegion(0f, 0f, 0.5f, 0.5f).Crop();

        Assert.Equal(new Vector4(-1f, -1f, 0.25f, 1f), Vector4.Transform(new Vector4(-1f, -1f, 0.25f, 1f), crop));
        Assert.Equal(new Vector4(2f, 2f, 0.5f, 2f), Vector4.Transform(new Vector4(0f, 0f, 0.5f, 2f), crop));
        // Its centre goes to the middle, and a point in the bottom right quarter falls outside.
        Assert.Equal(new Vector4(0f, 0f, 0f, 1f), Vector4.Transform(new Vector4(-0.5f, -0.5f, 0f, 1f), crop));
        Assert.Equal(new Vector4(2f, 2f, 0f, 1f), Vector4.Transform(new Vector4(0.5f, 0.5f, 0f, 1f), crop));
    }

    [Fact]
    public void A_point_on_the_plane_falls_inside_the_crop_of_the_screen_region_it_shows_in_and_outside_the_others()
    {
        var eye = new Vector3(1f, 2.5f, 3f);
        var view = Matrix4x4.CreateLookAt(eye, eye + new Vector3(0.2f, -0.4f, -1f), Vector3.UnitY);
        var lens = Projection.PerspectiveInfiniteReversedZ(MathF.PI / 3f, 16f / 9f, 0.1f);
        Assert.True(MirrorView.TryMake(view, lens, eye, 0.5f, out var mirror), "The camera is above the water.");

        // A point on the water to the right of the view's middle, where the screen shows it.
        var point = new Vector4(3.5f, 0.5f, -2f, 1f);
        var onScreen = Vector4.Transform(point, view * lens);
        var screen = new Vector2(onScreen.X / onScreen.W * 0.5f + 0.5f, onScreen.Y / onScreen.W * 0.5f + 0.5f);
        Assert.InRange(screen.X, 0.55f, 0.95f);

        var around = new PlanarRegion(screen.X - 0.05f, screen.Y - 0.05f, 0.1f, 0.1f);
        var across = around with { X = 1f - around.X - around.Width };
        Assert.True(Inside(Vector4.Transform(point, mirror.ViewProjection * around.Mirrored.Crop())));
        Assert.False(Inside(Vector4.Transform(point, mirror.ViewProjection * across.Mirrored.Crop())));
    }

    private static bool Inside(Vector4 clip) => MathF.Abs(clip.X) <= clip.W && MathF.Abs(clip.Y) <= clip.W;
}
