using System.Numerics;
using Rendition;

namespace Super.Tests;

public sealed class MeshDetailTests
{
    private static readonly Matrix4x4 Camera =
        Matrix4x4.CreateLookAt(new Vector3(0f, 0f, 10f), Vector3.Zero, Vector3.UnitY)
        * Projection.PerspectiveInfiniteReversedZ(MathF.PI / 2f, 1f, 0.1f);

    /// <summary>A flat grid facing +z, one unit wide.</summary>
    private static (Vertex[] Vertices, uint[] Indices) Grid(int quads)
    {
        var vertices = new Vertex[(quads + 1) * (quads + 1)];
        for (int i = 0; i < vertices.Length; i++)
        {
            var position = new Vector3(i % (quads + 1), i / (quads + 1), 0f) / quads;
            vertices[i] = new Vertex(position, Vector3.UnitZ, Vector4.UnitX, Vector2.Zero);
        }

        var indices = new List<uint>();
        for (int y = 0; y < quads; y++)
        {
            for (int x = 0; x < quads; x++)
            {
                uint corner = (uint)(y * (quads + 1) + x);
                uint above = corner + (uint)quads + 1;
                indices.AddRange([corner, corner + 1, above, above, corner + 1, above + 1]);
            }
        }

        return (vertices, indices.ToArray());
    }

    private static List<PartDetail> Details(float radius, params DetailLevel[] levels) =>
        [default, new PartDetail(Vector3.Zero, radius, levels)];

    [Fact]
    public void Shadow_bounds_reject_a_thin_wall_but_keep_it_when_rotated_or_displaced()
    {
        var (vertices, indices) = Grid(2);
        var part = MeshDetail.Full(vertices, indices);
        var measured = new DrawBalls();
        var view = new DetailView(Matrix4x4.Identity, Vector3.Zero, 1, 0, 0, far: true) { TestBoxes = true };
        var wall = At(Vector3.Zero) with
        {
            Transform = Matrix4x4.CreateScale(.1f, 6, 1) * Matrix4x4.CreateTranslation(1.2f, -3, .5f),
        };

        bool Visible(DrawItem draw, WindReach wind = default)
        {
            measured.Measure([draw], [default, part], wind);
            Assert.True(view.CanSee(measured.Balls[0]));
            return view.CanSee(measured.Balls[0], measured.HalfSizes[0]);
        }

        Assert.False(Visible(wall));
        Assert.True(Visible(wall with { Transform = wall.Transform * Matrix4x4.CreateRotationZ(.5f) }));
        Assert.True(Visible(wall with { Swim = new SwimMotion(.1f, 1, 0) }));
        Assert.True(Visible(wall with { Marks = DrawMarks.AlwaysDrawn }));
        Assert.True(Visible(wall with { Bones = new BoneRange(0, 1) }));
        Assert.True(Visible(wall, new WindReach(.5f, _ => 1f)));
    }

    private static DrawItem At(Vector3 position) => new()
    {
        IndexCount = 300,
        Transform = Matrix4x4.CreateTranslation(position),
        Detail = new DetailHandle(1),
    };

    private static DetailView View(float maxError = 1f) => new(Camera, new Vector3(0f, 0f, 10f), 500f, 0f, maxError);

    [Fact]
    public void A_part_knows_its_lowest_height_for_the_wind()
    {
        // The grid runs from 0 to 1 up y; lifted 2.5 and with only its upper half as the part, its foot is at 3.
        var (vertices, indices) = Grid(4);
        for (int i = 0; i < vertices.Length; i++)
        {
            vertices[i].Position += new Vector3(0f, 2.5f, 0f);
        }

        uint[] upperHalf = indices[(indices.Length / 2)..];

        Assert.Equal(3f, MeshDetail.Build(vertices, upperHalf, []).MinY, 1e-5f);
        Assert.Equal(3f, MeshDetail.Full(vertices, upperHalf).MinY, 1e-5f);
    }

    [Fact]
    public void A_part_knows_half_the_size_of_the_box_round_it()
    {
        // The grid runs from 0 to 1 across and up and is flat; its upper half is 1 wide and 0.5 tall.
        var (vertices, indices) = Grid(4);
        uint[] upperHalf = indices[(indices.Length / 2)..];
        var half = new Vector3(0.5f, 0.25f, 0f);

        Assert.Equal(half, MeshDetail.Build(vertices, upperHalf, []).HalfSize);
        Assert.Equal(half, MeshDetail.Full(vertices, upperHalf).HalfSize);
    }

    [Fact]
    public void A_part_whose_ball_is_grown_for_what_bones_do_has_no_box()
    {
        var part = new PartDetail(Vector3.Zero, 2f, []) { HalfSize = Vector3.One };

        Assert.Equal((4f, Vector3.Zero), (part.Grown(2f).Radius, part.Grown(2f).HalfSize));
        Assert.Equal((2f, Vector3.One), (part.Grown(1f).Radius, part.Grown(1f).HalfSize));
    }

    [Fact]
    public void Simplifying_uses_fewer_triangles_of_the_same_vertices()
    {
        var (vertices, indices) = Grid(32);

        uint[] simpler = MeshDetail.Simplify(vertices, indices, 0.25f);

        Assert.InRange(simpler.Length, 3, indices.Length / 4);
        Assert.All(simpler, index => Assert.Contains(index, indices));
    }

    [Fact]
    public void Simplifying_keeps_triangles_facing_the_same_way()
    {
        var (vertices, indices) = Grid(32);

        uint[] simpler = MeshDetail.Simplify(vertices, indices, 0.25f);

        for (int i = 0; i < simpler.Length; i += 3)
        {
            var a = vertices[simpler[i]].Position;
            var b = vertices[simpler[i + 1]].Position;
            var c = vertices[simpler[i + 2]].Position;
            Assert.True(Vector3.Cross(b - a, c - a).Z > 0f);
        }
    }

    [Fact]
    public void Levels_get_simpler_and_land_after_the_original_indices()
    {
        var (vertices, indices) = Grid(64);
        var all = new List<uint>(indices);

        var detail = MeshDetail.Build(vertices, indices, all);

        Assert.True(detail.Levels.Length > 1);
        Assert.Equal((uint)indices.Length, detail.Levels[0].FirstIndex);
        for (int i = 1; i < detail.Levels.Length; i++)
        {
            Assert.True(detail.Levels[i].IndexCount < detail.Levels[i - 1].IndexCount);
            Assert.True(detail.Levels[i].Error > detail.Levels[i - 1].Error);

            // Each level starts where the one before it ends.
            Assert.Equal(detail.Levels[i - 1].FirstIndex + detail.Levels[i - 1].IndexCount, detail.Levels[i].FirstIndex);
        }

        // The indices were really added, and each level is the model simplified by its own error.
        var last = detail.Levels[^1];
        Assert.Equal(all.Count, (int)(last.FirstIndex + last.IndexCount));
        foreach (var level in detail.Levels)
        {
            var slice = all.GetRange((int)level.FirstIndex, (int)level.IndexCount);
            Assert.Equal(MeshDetail.Simplify(vertices, indices, level.Error), slice);
        }

        Assert.Equal(new Vector3(0.5f, 0.5f, 0f), detail.Center);
    }

    [Fact]
    public void Draws_out_of_view_are_left_out_and_the_order_stays()
    {
        DrawItem[] draws = [At(new Vector3(-1f, 0f, 0f)), At(new Vector3(500f, 0f, 0f)), At(new Vector3(0f, 0f, 50f)), At(new Vector3(1f, 0f, 0f))];
        var selected = new DrawItem[draws.Length];

        int count = Picking.Select(View(), draws, Details(1f), selected);

        Assert.Equal(2, count);
        Assert.Equal(-1f, selected[0].Transform.M41);
        Assert.Equal(1f, selected[1].Transform.M41);
    }

    [Fact]
    public void A_draw_just_past_the_edge_stays_while_its_sphere_shows()
    {
        // At this distance the view is 20 wide, so x = 10.5 is outside it by half a unit.
        DrawItem[] draws = [At(new Vector3(10.5f, 0f, 0f))];
        var selected = new DrawItem[1];

        Assert.Equal(1, Picking.Select(View(), draws, Details(1f), selected));
        Assert.Equal(0, Picking.Select(View(), draws, Details(0.1f), selected));
    }

    [Fact]
    public void A_view_with_a_far_plane_leaves_out_what_is_past_the_end_of_its_depth()
    {
        // Depth here runs from 0, one unit from the eye, to 1. Half a unit from the eye is below 0, though inside the
        // view's sides, and a ball of 0.1 doesn't reach back in.
        var eye = new Vector3(0f, 0f, 10f);
        var clip = Matrix4x4.CreateLookAt(eye, Vector3.Zero, Vector3.UnitY) * Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 2f, 1f, 1f, 100f);
        DrawItem[] draws = [At(new Vector3(0f, 0f, 9.5f))];

        Assert.Equal(0, Picking.Select(new DetailView(clip, eye, 500f, 0f, 1f, far: true), draws, Details(0.1f), new DrawItem[1]));
        Assert.Equal(1, Picking.Select(new DetailView(clip, eye, 500f, 0f, 1f), draws, Details(0.1f), new DrawItem[1]));
        Assert.Equal(1, Picking.Select(new DetailView(clip, eye, 500f, 0f, 1f, far: true), draws, Details(0.6f), new DrawItem[1]));
    }

    [Fact]
    public void A_swimming_tail_counts_towards_the_sphere()
    {
        DrawItem[] draws = [At(new Vector3(10.5f, 0f, 0f)) with { Swim = new SwimMotion(1f, 1f, 0f) }];

        Assert.Equal(1, Picking.Select(View(), draws, Details(0.1f), new DrawItem[1]));
    }

    // At x = 10.5 a ball must reach about 0.354 (0.5 / √2) to touch the 90° view. A sway of 0.5 adds 0.52 at the tip.
    [Fact]
    public void A_swaying_draw_just_outside_the_view_is_kept_while_its_sway_could_bring_it_in()
    {
        DrawItem[] draws = [At(new Vector3(10.5f, 0f, 0f))];

        Assert.Equal(1, Picking.Select(View(), draws, Details(0.1f), new DrawItem[1], new WindReach(0.5f, _ => 1f)));
    }

    [Fact]
    public void The_same_draw_is_culled_in_a_calm_or_when_its_material_stands_still()
    {
        DrawItem[] draws = [At(new Vector3(10.5f, 0f, 0f))];

        Assert.Equal(0, Picking.Select(View(), draws, Details(0.1f), new DrawItem[1], new WindReach(0f, _ => 1f)));
        Assert.Equal(0, Picking.Select(View(), draws, Details(0.1f), new DrawItem[1], new WindReach(0.5f, _ => 0f)));
    }

    [Fact]
    public void The_sway_is_in_world_metres_so_a_shrunken_draw_reaches_as_far()
    {
        // Shrunk to a hundredth, a radius of 10 is 0.1 in the world. Scaling the 0.52 of sway too would leave 0.105.
        DrawItem[] draws = [At(new Vector3(10.5f, 0f, 0f)) with
        {
            Transform = Matrix4x4.CreateScale(0.01f) * Matrix4x4.CreateTranslation(10.5f, 0f, 0f),
        }];

        Assert.Equal(1, Picking.Select(View(), draws, Details(10f), new DrawItem[1], new WindReach(0.5f, _ => 1f)));
    }

    [Fact]
    public void The_wind_does_not_change_which_simpler_version_is_picked()
    {
        // 0.0195 off, 10 − 0.1 away, is 0.0195 × 500 / 9.9 ≈ 0.985 pixels, inside 1, so the simpler version is used.
        // Were the 0.52 of sway taken off the distance too, it would be 0.0195 × 500 / 9.38 ≈ 1.04 and stay in full.
        DrawItem[] draws = [At(Vector3.Zero)];
        var details = Details(0.1f, new DetailLevel(300, 60, 0.0195f));
        var selected = new DrawItem[1];

        Picking.Select(View(), draws, details, selected, new WindReach(0.5f, _ => 1f));

        Assert.Equal(60u, selected[0].IndexCount);
    }

    [Fact]
    public void Shadow_caster_balls_grow_by_how_far_the_draw_can_sway()
    {
        // 0.1 of part, plus 0.5 × 0.5 of lean and 0.02 of flutter.
        DrawItem[] draws = [At(new Vector3(1f, 2f, 3f))];
        var measured = new DrawBalls();

        measured.Measure(draws, Details(0.1f), new WindReach(0.5f, _ => 0.5f));
        var bounds = measured.Casters;
        Assert.Equal(1, bounds.Length);

        Assert.Equal(new Vector3(1f, 2f, 3f), new Vector3(bounds[0].X, bounds[0].Y, bounds[0].Z));
        Assert.Equal(0.37f, bounds[0].W, 1e-6f);
    }

    [Fact]
    public void Draws_without_detail_always_stay_in_full()
    {
        DrawItem[] draws = [At(new Vector3(500f, 0f, 0f)) with { Detail = default }];
        var selected = new DrawItem[1];

        Assert.Equal(1, Picking.Select(View(), draws, Details(1f), selected));
        Assert.Equal(300u, selected[0].IndexCount);
    }

    [Fact]
    public void Far_draws_get_the_simplest_level_that_no_one_would_notice()
    {
        var details = Details(0.1f, new DetailLevel(300, 100, 0.01f), new DetailLevel(400, 30, 0.1f));
        var selected = new DrawItem[3];

        // 500 pixels at one unit away: 50 per unit from 10 away, 5 from 100, 1,000 from 0.5.
        DrawItem[] draws = [At(new Vector3(0f, 0f, -90f)), At(Vector3.Zero), At(new Vector3(0f, 0f, 9.5f))];
        Picking.Select(View(), draws, details, selected);

        Assert.Equal((400u, 30u), (selected[0].FirstIndex, selected[0].IndexCount));
        Assert.Equal((300u, 100u), (selected[1].FirstIndex, selected[1].IndexCount));
        Assert.Equal((0u, 300u), (selected[2].FirstIndex, selected[2].IndexCount));
    }

    [Fact]
    public void A_view_that_does_not_cull_keeps_every_draw_in_order()
    {
        DrawItem[] draws = [At(new Vector3(-1f, 0f, 0f)), At(new Vector3(500f, 0f, 0f)), At(new Vector3(0f, 0f, 50f))];
        var selected = new DrawItem[draws.Length];
        var view = new DetailView(Camera, new Vector3(0f, 0f, 10f), 500f, 0f, 1f, cull: false);

        int count = Picking.Select(view, draws, Details(1f), selected);

        Assert.Equal(3, count);
        Assert.Equal([-1f, 500f, 0f], selected.Select(draw => draw.Transform.M41));
        Assert.Equal(50f, selected[2].Transform.M43);
    }

    [Fact]
    public void A_scaled_model_keeps_its_detail_for_longer()
    {
        var details = Details(0.1f, new DetailLevel(300, 100, 0.01f));
        DrawItem[] draws = [At(Vector3.Zero) with { Transform = Matrix4x4.CreateScale(10f) }];
        var selected = new DrawItem[1];

        Picking.Select(View(), draws, details, selected);

        Assert.Equal(300u, selected[0].IndexCount);
    }
}
