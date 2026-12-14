using System.Numerics;
using Rendition;

namespace Super.Tests;

public sealed class CameraLayersTests
{
    // Looks from z = 10 at the origin, with 500 pixels across a unit 1 m away.
    private static readonly Matrix4x4 Camera =
        Matrix4x4.CreateLookAt(new Vector3(0f, 0f, 10f), Vector3.Zero, Vector3.UnitY)
        * Projection.PerspectiveInfiniteReversedZ(MathF.PI / 2f, 1f, 0.1f);

    private static readonly List<PartDetail> Details = [default, new PartDetail(Vector3.Zero, 0.5f, [])];

    private static DetailView View(uint layers = 0, float smallestPixels = 0f) =>
        new(Camera, new Vector3(0f, 0f, 10f), 500f, 0f, 1f) { Layers = layers, SmallestPixels = smallestPixels };

    private static DrawItem At(Vector3 position, float scale = 1f, uint layers = 0, DrawMarks marks = DrawMarks.None) => new()
    {
        IndexCount = 300,
        Transform = Matrix4x4.CreateScale(scale) * Matrix4x4.CreateTranslation(position),
        Detail = new DetailHandle(1),
        Layers = layers,
        Marks = marks,
    };

    private static int[] Kept(in DetailView view, ReadOnlySpan<DrawItem> draws)
    {
        var selected = new DrawItem[draws.Length * 2];
        var sources = new int[draws.Length * 2];
        int count = Picking.Select(view, draws, Details, selected, sources: sources);
        return sources[..count];
    }

    [Fact]
    public void A_camera_on_layers_draws_what_shares_one_or_has_none()
    {
        DrawItem[] draws = [At(Vector3.Zero, layers: 0b10), At(Vector3.Zero), At(Vector3.Zero, layers: 0b01)];

        Assert.Equal([0, 1], Kept(View(layers: 0b10), draws));
        Assert.Equal([0, 1, 2], Kept(View(), draws));
    }

    [Fact]
    public void A_draw_smaller_than_the_smallest_pixels_is_left_out()
    {
        // 0.002 m across, 100 m away: 500 / 100 = 5 pixels a metre, so 0.01 pixels across.
        var tiny = At(new Vector3(0f, 0f, -90f), scale: 0.002f);

        // 1 m across, 9.5 m from its nearest point: about 53 pixels.
        var near = At(Vector3.Zero);

        Assert.Equal([1], Kept(View(smallestPixels: 1f), [tiny, near]));
        Assert.Equal([0, 1], Kept(View(smallestPixels: 0f), [tiny, near]));
    }

    [Fact]
    public void A_draw_always_drawn_is_never_too_small_or_out_of_view()
    {
        var tiny = At(new Vector3(0f, 0f, -90f), scale: 0.002f, marks: DrawMarks.AlwaysDrawn);
        var behind = At(new Vector3(0f, 0f, 20f), marks: DrawMarks.AlwaysDrawn);
        var plainBehind = At(new Vector3(0f, 0f, 20f));

        Assert.Equal([0, 1], Kept(View(smallestPixels: 1f), [tiny, behind, plainBehind]));
    }

    [Fact]
    public void A_draw_always_drawn_still_casts_from_where_it_is()
    {
        var measured = new DrawBalls();

        measured.Measure([At(new Vector3(3f, 0f, 0f), marks: DrawMarks.AlwaysDrawn)], Details);

        Assert.True(float.IsPositiveInfinity(measured.Balls[0].W));
        Assert.Equal(new Vector4(3f, 0f, 0f, 0.5f), Assert.Single(measured.Casters.ToArray()));
    }

    [Fact]
    public void A_draw_only_for_pictures_casts_no_shadow()
    {
        var measured = new DrawBalls();

        measured.Measure([At(Vector3.Zero, marks: DrawMarks.PicturesOnly), At(new Vector3(2f, 0f, 0f))], Details);

        Assert.Equal(new Vector4(2f, 0f, 0f, 0.5f), Assert.Single(measured.Casters.ToArray()));
    }

    [Fact]
    public void Draws_only_for_pictures_move_to_the_end_in_their_order()
    {
        DrawItem[] draws =
        [
            new() { IndexCount = 1 }, new() { IndexCount = 2, Marks = DrawMarks.PicturesOnly }, new() { IndexCount = 3 },
            new() { IndexCount = 4, Marks = DrawMarks.PicturesOnly }, new() { IndexCount = 5 },
        ];

        var split = new StudioSplit().Split(draws, out int sceneCount);

        Assert.Equal(3, sceneCount);
        Assert.Equal([1u, 3u, 5u, 2u, 4u], split.ToArray().Select(draw => draw.IndexCount));
    }

    [Fact]
    public void Draws_with_none_only_for_pictures_stay_where_they_are()
    {
        DrawItem[] draws = [new() { IndexCount = 1 }, new() { IndexCount = 2 }];

        var split = new StudioSplit().Split(draws, out int sceneCount);

        Assert.Equal(2, sceneCount);
        Assert.True(split == draws.AsSpan());
    }

    private enum Layer
    {
        Heroes = 0,
        Monsters = 3,
        Beyond = 32,
    }

    [Fact]
    public void Layers_of_an_enum_set_the_bit_of_each_value()
    {
        Assert.Equal(9u, Layers.Of(Layer.Heroes, Layer.Monsters).Mask);
    }

    [Fact]
    public void A_layer_past_31_is_refused()
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => Layers.Of(Layer.Beyond));

        Assert.StartsWith("Layer Beyond is 32, but layers can be from 0 to 31.", error.Message);
    }

    [Fact]
    public void A_camera_rig_hands_its_layers_to_the_camera()
    {
        var follow = new FollowCamera { Layers = new Layers(0b101) };
        follow.Update(Vector3.Zero, 1f / 30f);
        var overhead = new TopDownCamera { Layers = new Layers(0b101) };
        overhead.Update(1f / 30f);

        Assert.Equal(0b101u, follow.Current.Layers.Mask);
        Assert.Equal(0b101u, overhead.Current.Layers.Mask);
    }

    [Fact]
    public void A_camera_blend_takes_the_nearer_cameras_layers()
    {
        var near = new Super.Camera(Vector3.UnitZ, Vector3.Zero) { Layers = new Layers(1) };
        var far = near with { Layers = new Layers(2) };

        Assert.Equal(1u, Super.Camera.Lerp(near, far, 0.4f).Layers.Mask);
        Assert.Equal(2u, Super.Camera.Lerp(near, far, 0.6f).Layers.Mask);
    }

    [Fact]
    public void Layers_share_when_a_bit_is_in_both()
    {
        Assert.True(new Layers(0b0110).Shares(new Layers(0b0100)));
        Assert.False(new Layers(0b0110).Shares(new Layers(0b1001)));
        Assert.True(new Layers(0b0110).Shares(default));
    }
}
