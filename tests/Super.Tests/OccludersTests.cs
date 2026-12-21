using System.Numerics;
using Rendition;

namespace Super.Tests;

/// <summary>
/// What hides what: the farthest thing the camera saw in each cell of the screen, moved to where the camera is now, and
/// the balls that lie wholly behind it.
/// </summary>
public sealed class OccludersTests
{
    private const float Near = 0.1f;
    private const float Aspect = 16f / 9f;
    private const float Sky = float.PositiveInfinity;

    // 90 degrees from top to bottom, so a point x to the side and z ahead is x / (z * Aspect) across the screen,
    // from -1 at the left edge to 1 at the right, and column (that * 0.5 + 0.5) * 128 of the grid's 128.
    private static readonly Matrix4x4 Lens = Projection.PerspectiveInfiniteReversedZ(MathF.PI / 2f, Aspect, Near);

    private static readonly Vector3 Ahead = -Vector3.UnitZ;

    private static OccluderCamera Camera(Vector3 eye, Vector3 forward) =>
        new(Matrix4x4.CreateLookAt(eye, eye + forward, Vector3.UnitY) * Lens, eye);

    private static OccluderCamera AtOrigin => Camera(Vector3.Zero, Ahead);

    // A capture as the GPU gives it: reversed depth, the sky 0, with every cell of a column as far as distanceOf says.
    private static float[] Columns(Func<int, float> distanceOf) => Grid((column, _) => distanceOf(column));

    private static float[] Grid(Func<int, int, float> distanceOf)
    {
        var depths = new float[Occluders.Cells];
        for (int y = 0; y < Occluders.Height; y++)
        {
            for (int x = 0; x < Occluders.Width; x++)
            {
                float distance = distanceOf(x, y);
                depths[y * Occluders.Width + x] = float.IsPositiveInfinity(distance) ? 0f : Near / distance;
            }
        }

        return depths;
    }

    private static Occluders Seen(Func<int, float> distanceOf, OccluderCamera? now = null)
    {
        var occluders = new Occluders();
        occluders.Take(Columns(distanceOf), AtOrigin, now ?? AtOrigin);
        return occluders;
    }

    private static Vector4 Ball(float x, float y, float z, float radius) => new(x, y, z, radius);

    [Fact]
    public void Nothing_is_hidden_before_the_camera_has_seen_anything()
    {
        Assert.False(new Occluders().Hides(Ball(0f, 0f, -10f, 1f)));
    }

    [Fact]
    public void A_ball_behind_a_wall_across_the_screen_is_hidden()
    {
        Assert.True(Seen(_ => 5f).Hides(Ball(0f, 0f, -10f, 1f)));
    }

    [Fact]
    public void A_ball_in_front_of_the_wall_is_not_hidden()
    {
        Assert.False(Seen(_ => 5f).Hides(Ball(0f, 0f, -3f, 1f)));
    }

    [Fact]
    public void A_ball_that_reaches_through_the_wall_is_not_hidden()
    {
        // Its near side is 4.5 from the camera, in front of the wall at 5.
        Assert.False(Seen(_ => 5f).Hides(Ball(0f, 0f, -5.5f, 1f)));
    }

    [Fact]
    public void A_ball_is_hidden_only_where_the_wall_is()
    {
        // The wall fills the left half of the screen and the sky the right.
        var occluders = Seen(column => column < 64 ? 5f : Sky);

        Assert.True(occluders.Hides(Ball(-5f, 0f, -10f, 1f)));
        Assert.False(occluders.Hides(Ball(0f, 0f, -10f, 1f)));
        Assert.False(occluders.Hides(Ball(5f, 0f, -10f, 1f)));
    }

    [Fact]
    public void A_ball_seen_through_a_gap_one_cell_wide_is_not_hidden()
    {
        // Column 80's middle is 0.2578 across, so 20 ahead it is 0.2578 * Aspect * 20 = 9.17 to the side.
        var occluders = Seen(column => column == 80 ? Sky : 5f);

        Assert.False(occluders.Hides(Ball(9.17f, 0f, -20f, 0.05f)));
    }

    [Fact]
    public void A_ball_in_the_cell_beside_a_gap_is_not_hidden()
    {
        // What was seen is a few frames old, so a cell's edge is trusted one cell less than it shows.
        // Column 81's middle is 0.2734 across, 9.72 to the side 20 ahead.
        var occluders = Seen(column => column == 80 ? Sky : 5f);

        Assert.False(occluders.Hides(Ball(9.72f, 0f, -20f, 0.05f)));
    }

    [Fact]
    public void The_top_rows_of_what_was_seen_are_the_top_of_the_world()
    {
        // The wall fills the top half of the screen, which is up in the world, and the sky the bottom half.
        var occluders = new Occluders();
        occluders.Take(Grid((_, row) => row < 36 ? 5f : Sky), AtOrigin, AtOrigin);

        Assert.True(occluders.Hides(Ball(0f, 5f, -10f, 1f)));
        Assert.False(occluders.Hides(Ball(0f, -5f, -10f, 1f)));
    }

    [Fact]
    public void A_ball_two_cells_from_a_gap_is_hidden()
    {
        // Column 83's middle is 0.3047 across, 10.83 to the side 20 ahead, and the ball is well under a cell wide.
        var occluders = Seen(column => column == 80 ? Sky : 5f);

        Assert.True(occluders.Hides(Ball(10.83f, 0f, -20f, 0.05f)));
    }

    [Fact]
    public void A_ball_always_drawn_is_never_hidden()
    {
        Assert.False(Seen(_ => 5f).Hides(Ball(0f, 0f, -10f, float.PositiveInfinity)));
    }

    [Fact]
    public void A_ball_round_the_camera_is_not_hidden()
    {
        Assert.False(Seen(_ => 0.5f).Hides(Ball(0f, 0f, -1f, 2f)));
    }

    [Fact]
    public void A_ball_stays_hidden_when_the_camera_turns()
    {
        // The wall is the plane 5 ahead of the first camera, left of its middle. The camera then turns 20 degrees left.
        var turned = Camera(Vector3.Zero, Vector3.Transform(Ahead, Matrix4x4.CreateRotationY(20f * MathF.PI / 180f)));
        var occluders = Seen(column => column < 64 ? 5f : Sky, turned);

        Assert.True(occluders.Hides(Ball(-5f, 0f, -10f, 1f)));
    }

    [Fact]
    public void A_ball_in_what_a_turn_brings_into_view_is_not_hidden()
    {
        // The first camera saw 60.6 degrees to each side. Turned 20 left, the camera sees 20 more on the left that
        // nothing is known of: this ball is behind the wall's plane, 70 degrees left of where the first camera looked.
        var turned = Camera(Vector3.Zero, Vector3.Transform(Ahead, Matrix4x4.CreateRotationY(20f * MathF.PI / 180f)));
        var occluders = Seen(column => column < 64 ? 5f : Sky, turned);

        Assert.False(occluders.Hides(Ball(-16.48f, 0f, -6f, 0.5f)));
    }

    [Theory]
    [InlineData(1f)]
    [InlineData(3f)]
    public void A_ball_stays_hidden_when_the_camera_moves_towards_the_wall(float radius)
    {
        // The wall's cells spread out by 10 / 8 as it comes closer, which leaves cells none of them lands in.
        var occluders = Seen(_ => 10f, Camera(new Vector3(0f, 0f, -2f), Ahead));

        Assert.True(occluders.Hides(Ball(0f, 0f, -20f, radius)));
    }

    [Fact]
    public void A_gap_that_comes_to_share_a_cell_with_the_wall_beside_it_stays_a_gap()
    {
        // The camera backs away 2 from a wall 10 ahead, which draws the wall's cells together by 10 / 12, while the sky
        // seen in column 85 stays there: the wall from column 89 joins it. Its middle is 0.3359 across, 11.94 to the
        // side 20 ahead.
        var occluders = Seen(column => column == 85 ? Sky : 10f, Camera(new Vector3(0f, 0f, 2f), Ahead));

        Assert.False(occluders.Hides(Ball(11.94f, 0f, -18f, 0.05f)));
        Assert.True(occluders.Hides(Ball(0f, 0f, -18f, 0.2f)));
    }

    [Fact]
    public void What_comes_out_from_behind_a_near_thing_is_not_hidden()
    {
        // A pillar 2 ahead fills the left half, and a wall 50 ahead the right. The camera steps 0.4 right, so the
        // pillar's edge moves from column 64 to 57 while the far wall's barely moves: columns 57 to 63 show what was
        // behind the pillar. The ball is 100 ahead in column 60.
        var occluders = Seen(column => column < 64 ? 2f : 50f, Camera(new Vector3(0.4f, 0f, 0f), Ahead));

        Assert.False(occluders.Hides(Ball(-9.32f, 0f, -100f, 0.5f)));
        Assert.True(occluders.Hides(Ball(-80f, 0f, -100f, 0.5f)));
        Assert.True(occluders.Hides(Ball(101.8f, 0f, -100f, 0.5f)));
    }

    [Fact]
    public void A_sliver_from_behind_a_near_thing_is_not_filled_from_its_sides()
    {
        // As above with a step of 0.07, which opens column 63 alone, between the pillar at 2 and the wall at 50.
        var occluders = Seen(column => column < 64 ? 2f : 50f, Camera(new Vector3(0.07f, 0f, 0f), Ahead));

        Assert.False(occluders.Hides(Ball(-1.319f, 0f, -100f, 0.3f)));
    }

    [Fact]
    public void What_was_seen_from_somewhere_else_hides_nothing_near()
    {
        // The camera jumps 2 to the side, further than a wall 5 away can be trusted from.
        var occluders = Seen(_ => 5f, Camera(new Vector3(2f, 0f, 0f), Ahead));

        Assert.False(occluders.Hides(Ball(2f, 0f, -10f, 1f)));
    }

    [Fact]
    public void A_far_wall_still_hides_after_a_small_step()
    {
        var occluders = Seen(_ => 100f, Camera(new Vector3(2f, 0f, 0f), Ahead));

        Assert.True(occluders.Hides(Ball(2f, 0f, -200f, 1f)));
    }

    [Fact]
    public void Nothing_is_hidden_from_a_camera_without_perspective()
    {
        var flat = new OccluderCamera(
            Matrix4x4.CreateLookAt(Vector3.Zero, Ahead, Vector3.UnitY) * Projection.OrthographicReversedZ(10f, Aspect, Near, 100f), Vector3.Zero);
        var occluders = new Occluders();
        occluders.Take(Columns(_ => 5f), AtOrigin, flat);

        Assert.False(occluders.Hides(Ball(0f, 0f, -10f, 1f)));
    }

    [Fact]
    public void Nothing_is_hidden_once_cleared()
    {
        var occluders = Seen(_ => 5f);
        occluders.Clear();

        Assert.False(occluders.Hides(Ball(0f, 0f, -10f, 1f)));
    }

    // A model whose ball has radius 1, where a draw's Transform puts it.
    private static List<PartDetail> Model => [default, new PartDetail(Vector3.Zero, 1f, [])];

    private static DrawItem At(float x, float z, DrawMarks marks = DrawMarks.None) => new()
    {
        IndexCount = 300,
        Transform = Matrix4x4.CreateTranslation(x, 0f, z),
        Detail = new DetailHandle(1),
        Marks = marks,
    };

    private static DetailView View(Occluders? occluders) =>
        new(AtOrigin.ViewProjection, Vector3.Zero, 500f, 0f, 1f) { Occluders = occluders };

    [Fact]
    public void A_view_leaves_out_and_counts_the_draws_behind_what_the_camera_saw()
    {
        // The wall fills the left half of the screen: the first draw is behind it, the second beside it, and the third
        // behind it but always drawn.
        DrawItem[] draws = [At(-5f, -10f), At(5f, -10f), At(-5f, -10f, DrawMarks.AlwaysDrawn)];
        var measured = new DrawBalls();
        measured.Measure(draws, Model);
        var selected = new DrawItem[6];

        int kept = DrawSelection.Select(View(Seen(column => column < 64 ? 5f : Sky)), draws, measured, selected, out var left);

        Assert.Equal((2, 1), (kept, left.Hidden));
        Assert.Equal([draws[1].Transform, draws[2].Transform], [selected[0].Transform, selected[1].Transform]);
    }

    [Fact]
    public void A_view_that_was_given_nothing_seen_keeps_the_draws_behind_the_wall()
    {
        DrawItem[] draws = [At(-5f, -10f), At(5f, -10f)];
        var measured = new DrawBalls();
        measured.Measure(draws, Model);

        int kept = DrawSelection.Select(View(null), draws, measured, new DrawItem[4], out var left);

        Assert.Equal((2, 0), (kept, left.Hidden));
    }

    private static readonly Vector3 Slab = new(3f, 3f, 0.2f);

    [Fact]
    public void No_box_is_hidden_before_the_camera_has_seen_anything()
    {
        Assert.False(new Occluders().Hides(new Vector3(0f, 0f, -10f), Vector3.One, Matrix4x4.Identity));
    }

    [Fact]
    public void A_flat_box_close_behind_the_wall_is_hidden_though_the_ball_round_it_is_not()
    {
        // The wall is 5 away and the slab's near face 5.8, but the ball round the slab reaches to 1.75.
        var occluders = Seen(_ => 5f);

        Assert.True(occluders.Hides(new Vector3(0f, 0f, -6f), Slab, Matrix4x4.Identity));
        Assert.False(occluders.Hides(Ball(0f, 0f, -6f, Slab.Length())));
    }

    [Fact]
    public void A_box_in_front_of_the_wall_is_not_hidden()
    {
        Assert.False(Seen(_ => 5f).Hides(new Vector3(0f, 0f, -3f), Slab, Matrix4x4.Identity));
    }

    [Fact]
    public void A_box_is_hidden_only_where_the_wall_is()
    {
        // The wall fills the left half of the screen.
        var occluders = Seen(column => column < 64 ? 5f : Sky);

        Assert.True(occluders.Hides(new Vector3(-5f, 0f, -10f), Vector3.One, Matrix4x4.Identity));
        Assert.False(occluders.Hides(new Vector3(0f, 0f, -10f), Vector3.One, Matrix4x4.Identity));
        Assert.False(occluders.Hides(new Vector3(5f, 0f, -10f), Vector3.One, Matrix4x4.Identity));
    }


    [Fact]
    public void A_box_is_hidden_by_the_top_rows_when_it_is_up_in_the_world()
    {
        var occluders = new Occluders();
        occluders.Take(Grid((_, row) => row < 36 ? 5f : Sky), AtOrigin, AtOrigin);

        Assert.True(occluders.Hides(new Vector3(0f, 5f, -10f), Vector3.One, Matrix4x4.Identity));
        Assert.False(occluders.Hides(new Vector3(0f, -5f, -10f), Vector3.One, Matrix4x4.Identity));
    }
    [Fact]
    public void A_box_is_where_its_transform_puts_it()
    {
        // A beam 8 long, 8 behind the camera and 3 behind the wall. Turned to point at the camera, its end is 4 away,
        // in front of the wall.
        var occluders = Seen(_ => 5f);
        var beam = new Vector3(4f, 0.5f, 0.5f);
        var away = Matrix4x4.CreateTranslation(0f, 0f, -8f);

        Assert.True(occluders.Hides(Vector3.Zero, beam, away));
        Assert.False(occluders.Hides(Vector3.Zero, beam, Matrix4x4.CreateRotationY(MathF.PI / 2f) * away));
    }

    // A slab 6 wide and tall and 0.4 deep, with the ball round it.
    private static List<PartDetail> SlabModel(Vector3 half) => [default, new PartDetail(Vector3.Zero, Slab.Length(), []) { HalfSize = half }];

    private static (int Kept, int Hidden) SelectBehindWall(DrawItem draw, Vector3 half)
    {
        DrawItem[] draws = [draw];
        var measured = new DrawBalls();
        measured.Measure(draws, SlabModel(half));
        int kept = DrawSelection.Select(View(Seen(_ => 5f)), draws, measured, new DrawItem[2], out var left);
        return (kept, left.Hidden);
    }

    private static (int Kept, LineDraw[] Lines) MarkBehindWall(DrawItem draw, Vector3 half)
    {
        DrawItem[] draws = [draw];
        var measured = new DrawBalls();
        measured.Measure(draws, SlabModel(half));
        var marks = new HiddenMarks();
        var view = View(Seen(_ => 5f)) with { Marks = marks };
        int kept = DrawSelection.Select(view, draws, measured, new DrawItem[2], out _);
        return (kept, marks.Lines.ToArray());
    }

    // The lowest and highest corner the lines reach, to the millimetre.
    private static Vector3 Low(LineDraw[] lines) =>
        Rounded(lines.Aggregate(new Vector3(float.MaxValue), (low, line) => Vector3.Min(low, Vector3.Min(line.From, line.To))));

    private static Vector3 High(LineDraw[] lines) =>
        Rounded(lines.Aggregate(new Vector3(float.MinValue), (high, line) => Vector3.Max(high, Vector3.Max(line.From, line.To))));

    private static Vector3 Rounded(Vector3 point) => new(MathF.Round(point.X, 3), MathF.Round(point.Y, 3), MathF.Round(point.Z, 3));

    [Fact]
    public void A_view_with_marks_outlines_the_box_of_a_draw_it_leaves_out_as_hidden()
    {
        var (kept, lines) = MarkBehindWall(At(0f, -6f), Slab);

        Assert.Equal(0, kept);
        Assert.Equal(12, lines.Length);
        // The slab is 6 wide and tall and 0.4 deep, 6 ahead.
        Assert.Equal(new Vector3(-3f, -3f, -6.2f), Low(lines));
        Assert.Equal(new Vector3(3f, 3f, -5.8f), High(lines));
    }

    [Fact]
    public void A_view_with_marks_outlines_the_ball_of_a_hidden_draw_that_has_no_box()
    {
        var (kept, lines) = MarkBehindWall(At(0f, -20f), default);

        Assert.Equal(0, kept);
        Assert.Equal(12, lines.Length);
        // The ball round the slab is 4.247 across: the root of 3² + 3² + 0.2².
        Assert.Equal(new Vector3(-4.247f, -4.247f, -24.247f), Low(lines));
    }

    [Fact]
    public void A_view_with_marks_outlines_nothing_it_draws()
    {
        var (kept, lines) = MarkBehindWall(At(0f, -3f), Slab);

        Assert.Equal(1, kept);
        Assert.Empty(lines);
    }

    [Fact]
    public void A_view_leaves_out_a_draw_whose_box_is_behind_the_wall_though_its_ball_is_not()
    {
        Assert.Equal((0, 1), SelectBehindWall(At(0f, -6f), Slab));
    }

    [Fact]
    public void A_view_keeps_a_draw_with_no_box_whose_ball_reaches_through_the_wall()
    {
        Assert.Equal((1, 0), SelectBehindWall(At(0f, -6f), default));
    }

    [Fact]
    public void A_view_keeps_a_draw_that_can_swim_through_the_wall()
    {
        // Its near face is 0.8 behind the wall, and it swims 1 each way.
        var fish = At(0f, -6f) with { Swim = new SwimMotion(1f, 1f, 0f) };

        Assert.Equal((1, 0), SelectBehindWall(fish, Slab));
    }

    [Fact]
    public void A_view_leaves_out_a_scaled_draw_by_its_box_as_scaled()
    {
        // Twice the size and 12 away, the slab's near face is 11.6 away; at 5.4 away it would reach to 5, which is
        // not clear of the wall.
        var scale = Matrix4x4.CreateScale(2f);

        Assert.Equal((0, 1), SelectBehindWall(At(0f, 0f) with { Transform = scale * Matrix4x4.CreateTranslation(0f, 0f, -12f) }, Slab));
        Assert.Equal((1, 0), SelectBehindWall(At(0f, 0f) with { Transform = scale * Matrix4x4.CreateTranslation(0f, 0f, -5.4f) }, Slab));
    }
}
