using System.Numerics;
using Super.Ui;

namespace Super.Tests;

public class CameraSightTests
{
    private static readonly Vector2 Screen = new(1280f, 720f);
    private static readonly Vector2 Square = new(720f, 720f);

    // One unit from the origin with a quarter turn of view: at the origin's depth it sees one unit up and down, and
    // 16/9 of that, 1.777, to each side on a widescreen.
    private static readonly Camera Wide = new(new Vector3(0f, 0f, 1f), Vector3.Zero, MathF.PI / 2f);

    private static readonly Camera Flat = Camera.Orthographic(new Vector3(0f, 0f, 5f), Vector3.Zero, size: 8f);

    [Fact]
    public void A_point_is_seen_up_to_the_top_of_the_view()
    {
        Assert.True(Wide.CanSee(new Vector3(0f, 0.99f, 0f), Screen));
        Assert.False(Wide.CanSee(new Vector3(0f, 1.01f, 0f), Screen));
        Assert.True(Wide.CanSee(new Vector3(0f, -0.99f, 0f), Screen));
        Assert.False(Wide.CanSee(new Vector3(0f, -1.01f, 0f), Screen));
    }

    [Fact]
    public void A_point_is_seen_up_to_the_side_of_the_view()
    {
        Assert.True(Wide.CanSee(new Vector3(1.7f, 0f, 0f), Screen));
        Assert.False(Wide.CanSee(new Vector3(1.8f, 0f, 0f), Screen));
        Assert.True(Wide.CanSee(new Vector3(-1.7f, 0f, 0f), Screen));
        Assert.False(Wide.CanSee(new Vector3(-1.8f, 0f, 0f), Screen));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_point_behind_the_camera_is_not_seen(bool orthographic)
    {
        var camera = new Camera(new Vector3(0f, 0f, 5f), Vector3.Zero) { Size = orthographic ? 8f : 0f };

        Assert.True(camera.CanSee(new Vector3(0f, 0f, 4f), Screen));
        Assert.False(camera.CanSee(new Vector3(0f, 0f, 6f), Screen));
    }

    [Fact]
    public void A_ball_is_seen_when_any_of_it_reaches_into_the_view()
    {
        // The top of the view slopes at an eighth of a turn, so a centre half a unit above it is 0.354 away from it.
        var center = new Vector3(0f, 1.5f, 0f);

        Assert.True(Wide.CanSee(center, 0.4f, Screen));
        Assert.False(Wide.CanSee(center, 0.3f, Screen));
    }

    [Fact]
    public void A_box_is_seen_when_it_straddles_the_side()
    {
        Assert.True(Wide.CanSee(new Vector3(1.6f, -0.1f, -0.1f), new Vector3(2.5f, 0.1f, 0.1f), Screen));
        Assert.False(Wide.CanSee(new Vector3(2.0f, -0.1f, -0.1f), new Vector3(2.5f, 0.1f, 0.1f), Screen));
        Assert.True(Wide.CanSee(new Vector3(-2.5f, -0.1f, -0.1f), new Vector3(-1.6f, 0.1f, 0.1f), Screen));
        Assert.False(Wide.CanSee(new Vector3(-2.5f, -0.1f, -0.1f), new Vector3(-2.0f, 0.1f, 0.1f), Screen));
    }

    [Fact]
    public void A_box_round_the_whole_view_is_seen()
    {
        Assert.True(Wide.CanSee(new Vector3(-50f), new Vector3(50f), Screen));
    }

    [Fact]
    public void An_orthographic_camera_sees_half_its_size_up_and_down()
    {
        Assert.True(Flat.CanSee(new Vector3(0f, 3.9f, 0f), Screen));
        Assert.False(Flat.CanSee(new Vector3(0f, 4.1f, 0f), Screen));
        Assert.True(Flat.CanSee(new Vector3(7f, 0f, -20f), Screen));
        Assert.False(Flat.CanSee(new Vector3(7.2f, 0f, -20f), Screen));
    }

    [Fact]
    public void An_orthographic_camera_sees_no_further_than_its_reach()
    {
        var near = Flat with { Reach = 10f };

        Assert.True(near.CanSee(new Vector3(0f, 0f, -4f), Screen));
        Assert.False(near.CanSee(new Vector3(0f, 0f, -6f), Screen));
        Assert.True(Flat.CanSee(new Vector3(0f, 0f, -6f), Screen));
    }

    [Fact]
    public void A_shifted_camera_sees_what_its_picture_slid_to()
    {
        // Half a screen to the right puts the sides at -1.5 and 0.5 half-widths: -2.667 and 0.889.
        var shifted = Wide with { Shift = new Vector2(0.5f, 0f) };
        var right = new Vector3(1f, 0f, 0f);
        var left = new Vector3(-2.5f, 0f, 0f);

        Assert.True(Wide.CanSee(right, Screen));
        Assert.False(shifted.CanSee(right, Screen));
        Assert.False(Wide.CanSee(left, Screen));
        Assert.True(shifted.CanSee(left, Screen));
    }

    [Fact]
    public void A_camera_kept_wide_sees_more_above_on_a_narrow_screen()
    {
        var point = new Vector3(0f, 1.5f, 0f);

        Assert.False(Wide.CanSee(point, Square));
        Assert.True((Wide with { WideAs = 16f / 9f }).CanSee(point, Square));
    }

    [Fact]
    public void A_sheared_camera_sees_what_slides_into_its_picture()
    {
        // Three units beyond the target the image has moved three to the right, so -9 shows at -6, inside 7.11.
        var sheared = Flat with { Shear = new Vector2(1f, 0f) };
        var point = new Vector3(-9f, 0f, -3f);

        Assert.False(Flat.CanSee(point, Screen));
        Assert.True(sheared.CanSee(point, Screen));
    }

    [Fact]
    public void Pixels_across_is_how_wide_a_ball_shows()
    {
        // A view two units tall on 720 pixels is 360 pixels a unit; one eight units tall is 90.
        Assert.Equal(360f, Wide.PixelsAcross(Vector3.Zero, 0.5f, Screen), 0.01f);
        Assert.Equal(180f, Wide.PixelsAcross(new Vector3(0f, 0f, -1f), 0.5f, Screen), 0.01f);
        Assert.Equal(180f, Flat.PixelsAcross(Vector3.Zero, 1f, Screen), 0.01f);
        Assert.Equal(180f, Flat.PixelsAcross(new Vector3(0f, 0f, -30f), 1f, Screen), 0.01f);
    }

    [Fact]
    public void A_screen_box_frames_a_ball()
    {
        var box = Wide.ScreenBox(Vector3.Zero, 0.5f, Screen)!.Value;

        Assert.Equal(460f, box.X, 0.01f);
        Assert.Equal(180f, box.Y, 0.01f);
        Assert.Equal(360f, box.Width, 0.01f);
        Assert.Equal(360f, box.Height, 0.01f);
    }

    [Fact]
    public void A_screen_box_follows_a_ball_towards_the_top()
    {
        // Half a unit up is a quarter of the screen: 180 pixels above the middle.
        var box = Wide.ScreenBox(new Vector3(0f, 0.5f, 0f), 0.25f, Screen)!.Value;

        Assert.Equal(550f, box.X, 0.01f);
        Assert.Equal(90f, box.Y, 0.01f);
        Assert.Equal(180f, box.Width, 0.01f);
    }

    [Fact]
    public void A_ball_out_of_view_has_no_screen_box()
    {
        Assert.Null(Wide.ScreenBox(new Vector3(0f, 0f, 5f), 0.5f, Screen));
        Assert.Null(Wide.ScreenBox(new Vector3(10f, 0f, 0f), 0.5f, Screen));
    }

    [Fact]
    public void A_ball_round_the_camera_fills_the_screen()
    {
        // Its centre is behind the camera, but it reaches in front.
        var center = new Vector3(0f, 0f, 1.5f);

        Assert.True(Wide.CanSee(center, 2f, Screen));
        Assert.Equal(new UiRect(0f, 0f, 1280f, 720f), Wide.ScreenBox(center, 2f, Screen));
    }

    [Fact]
    public void Facing_is_the_angle_away_from_where_the_camera_looks()
    {
        Assert.Equal(0f, Wide.Facing(Vector3.Zero), 0.0001f);
        Assert.Equal(MathF.PI / 4f, Wide.Facing(new Vector3(1f, 0f, 0f)), 0.0001f);
        Assert.Equal(MathF.PI / 2f, Wide.Facing(new Vector3(3f, 0f, 1f)), 0.0001f);
        Assert.Equal(MathF.PI, Wide.Facing(new Vector3(0f, 0f, 2f)), 0.0001f);
        Assert.Equal(0f, Wide.Facing(Wide.Position));
    }
}
