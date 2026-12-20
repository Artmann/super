using System.Numerics;
using Rendition;
using Super.Testing;

namespace Super.Tests;

/// <summary>A draw's own range: how small it may get, how far it casts a shadow, and the swap with a merged stand-in.</summary>
public sealed class VisibilityRangeTests
{
    private static readonly Vector3 Eye = new(0f, 0f, 10f);

    private static readonly Matrix4x4 Camera =
        Matrix4x4.CreateLookAt(Eye, Vector3.Zero, Vector3.UnitY)
        * Projection.PerspectiveInfiniteReversedZ(MathF.PI / 2f, 1f, 0.1f);

    // 500 pixels per unit one unit away. A ball of radius 1 at the origin has its near side 9 from the eye, so it
    // is 2 * 500 / 9 = 111.1 pixels across.
    private const float PixelsAtOneUnit = 500f;

    private static DetailView View(bool shadow = false) => new(Camera, Eye, PixelsAtOneUnit, 0f, 1f) { Shadow = shadow };

    private static FadeRules Rules(bool smooth = true, bool ranges = true, bool merged = true) => new(Eye, smooth)
    {
        Ranges = new RangeRules(PixelsAtOneUnit, 0f) { Off = !ranges, MergedOff = !merged },
    };

    private static List<PartDetail> Ball(float radius = 1f) => [default, new PartDetail(Vector3.Zero, radius, [])];

    private static DrawItem AtOrigin(VisibilityRange range, DrawMarks marks = DrawMarks.None) => new()
    {
        IndexCount = 300,
        Transform = Matrix4x4.Identity,
        Detail = new DetailHandle(1),
        Range = range,
        Marks = marks,
    };

    private static DrawItem[] Select(DrawItem draw, FadeRules? rules, bool shadow = false, float radius = 1f)
    {
        var selected = new DrawItem[2];
        int count = Picking.Select(View(shadow), [draw], Ball(radius), selected, fades: rules);
        return selected[..count];
    }

    [Fact]
    public void A_draw_smaller_on_screen_than_its_own_smallest_size_is_left_out()
    {
        Assert.Empty(Select(AtOrigin(new VisibilityRange { SmallestPixels = 200f }), Rules()));
    }

    [Fact]
    public void A_draw_well_above_its_own_smallest_size_is_drawn_whole()
    {
        var drawn = Assert.Single(Select(AtOrigin(new VisibilityRange { SmallestPixels = 50f }), Rules()));

        Assert.Equal(0f, drawn.Dither);
    }

    [Fact]
    public void A_draw_just_above_its_own_smallest_size_dithers_away()
    {
        // 111.1 pixels is 1.111 times the 100 it needs, 0.111 into a band a quarter wide: 0.444 of it shows.
        var drawn = Assert.Single(Select(AtOrigin(new VisibilityRange { SmallestPixels = 100f }), Rules()));

        Assert.Equal(0.4444f, drawn.Dither, 1e-3f);
    }

    [Fact]
    public void With_fades_off_a_draw_just_above_its_own_smallest_size_is_drawn_whole()
    {
        var drawn = Assert.Single(Select(AtOrigin(new VisibilityRange { SmallestPixels = 100f }), Rules(smooth: false)));

        Assert.Equal(0f, drawn.Dither);
    }

    [Fact]
    public void A_shadow_is_left_out_with_the_draw_that_is_too_small()
    {
        Assert.Empty(Select(AtOrigin(new VisibilityRange { SmallestPixels = 200f }), Rules(), shadow: true));
    }

    [Fact]
    public void A_draw_that_is_always_drawn_is_never_too_small()
    {
        var drawn = Assert.Single(Select(AtOrigin(new VisibilityRange { SmallestPixels = 200f }, DrawMarks.AlwaysDrawn), Rules()));

        Assert.Equal(0f, drawn.Dither);
    }

    [Fact]
    public void With_ranges_off_a_draw_keeps_to_no_smallest_size_of_its_own()
    {
        var drawn = Assert.Single(Select(AtOrigin(new VisibilityRange { SmallestPixels = 200f }), Rules(ranges: false)));

        Assert.Equal(0f, drawn.Dither);
    }

    [Fact]
    public void Rules_that_know_no_screen_leave_nothing_out_for_its_size()
    {
        Assert.Single(Select(AtOrigin(new VisibilityRange { SmallestPixels = 200f }), new FadeRules(Eye, smooth: true)));
    }

    [Fact]
    public void A_draw_past_its_shadow_range_is_drawn_but_casts_no_shadow()
    {
        var draw = AtOrigin(new VisibilityRange { Shadows = new DistanceFade(2f, 8f) });

        Assert.Equal(0f, Assert.Single(Select(draw, Rules())).Dither);
        Assert.Empty(Select(draw, Rules(), shadow: true));
    }

    [Fact]
    public void A_draw_halfway_through_its_shadow_range_casts_half_a_shadow()
    {
        // 10 m from the eye, halfway from 5 to 15.
        var draw = AtOrigin(new VisibilityRange { Shadows = new DistanceFade(5f, 15f) });

        Assert.Equal(0.5f, Assert.Single(Select(draw, Rules(), shadow: true)).Dither, 1e-5f);
    }

    [Fact]
    public void With_ranges_off_a_draw_past_its_shadow_range_still_casts_one()
    {
        var draw = AtOrigin(new VisibilityRange { Shadows = new DistanceFade(2f, 8f) });

        Assert.Single(Select(draw, Rules(ranges: false), shadow: true));
    }

    [Fact]
    public void The_suns_shadows_are_not_fitted_to_a_draw_past_its_shadow_range()
    {
        var measured = new DrawBalls();
        DrawItem[] draws =
        [
            AtOrigin(new VisibilityRange { Shadows = new DistanceFade(2f, 8f) }),
            AtOrigin(new VisibilityRange { Shadows = new DistanceFade(20f, 30f) }),
        ];

        measured.Measure(draws, Ball(), fades: Rules());

        Assert.Equal(1, measured.Casters.Length);
    }

    [Theory]
    [InlineData(2f, 8f, 0f)] // Past the swap: the stand-in is whole.
    [InlineData(5f, 15f, -0.5f)] // Halfway: the half of the pixels the parts leave.
    public void A_stand_in_shows_from_where_its_swap_starts(float start, float end, float dither)
    {
        var drawn = Assert.Single(Select(AtOrigin(new VisibilityRange { StandsIn = new DistanceFade(start, end) }), Rules()));

        Assert.Equal(dither, drawn.Dither, 1e-5f);
    }

    [Fact]
    public void A_stand_in_is_left_out_nearer_than_its_swap()
    {
        Assert.Empty(Select(AtOrigin(new VisibilityRange { StandsIn = new DistanceFade(20f, 30f) }), Rules()));
    }

    [Fact]
    public void A_part_halfway_through_the_swap_keeps_the_half_its_stand_in_leaves()
    {
        var drawn = Assert.Single(Select(AtOrigin(new VisibilityRange { GivesWay = new DistanceFade(5f, 15f) }), Rules()));

        Assert.Equal(0.5f, drawn.Dither, 1e-5f);
    }

    [Fact]
    public void A_part_past_the_swap_is_left_out()
    {
        Assert.Empty(Select(AtOrigin(new VisibilityRange { GivesWay = new DistanceFade(2f, 8f) }), Rules()));
    }

    [Fact]
    public void A_part_swaps_by_the_distance_to_the_place_it_shares_with_its_stand_in()
    {
        // The part is 10 from the eye, halfway through the swap, but the place's middle is 20 away, past it.
        var range = new VisibilityRange { GivesWay = new DistanceFade(5f, 15f), SwapFrom = new Vector3(0f, 0f, -10f) };

        Assert.Empty(Select(AtOrigin(range), Rules()));
    }

    [Fact]
    public void A_stand_in_swaps_by_the_distance_to_the_place_it_shares_with_its_parts()
    {
        // The stand-in's own middle is 10 from the eye, halfway in, but the place's middle is 4 away, nearer than the swap.
        var range = new VisibilityRange { StandsIn = new DistanceFade(5f, 15f), SwapFrom = new Vector3(0f, 0f, 6f) };

        Assert.Empty(Select(AtOrigin(range), Rules()));
    }

    [Fact]
    public void A_shadow_range_is_measured_from_the_draw_whatever_place_it_swaps_from()
    {
        var range = new VisibilityRange { Shadows = new DistanceFade(5f, 15f), SwapFrom = new Vector3(0f, 0f, -100f) };

        var drawn = Assert.Single(Select(AtOrigin(range), Rules(), shadow: true));

        Assert.Equal(0.5f, drawn.Dither, 1e-5f);
    }

    [Fact]
    public void With_merged_models_off_the_parts_stay_and_the_stand_in_is_never_drawn()
    {
        var rules = Rules(merged: false);

        Assert.Equal(0f, Assert.Single(Select(AtOrigin(new VisibilityRange { GivesWay = new DistanceFade(2f, 8f) }), rules)).Dither);
        Assert.Empty(Select(AtOrigin(new VisibilityRange { StandsIn = new DistanceFade(2f, 8f) }), rules));
    }

    [Fact]
    public void With_fades_off_the_swap_is_a_cut_at_its_middle()
    {
        var rules = Rules(smooth: false);

        // 10 m away: before the middle of 8 to 16, past the middle of 2 to 14.
        Assert.Single(Select(AtOrigin(new VisibilityRange { GivesWay = new DistanceFade(8f, 16f) }), rules));
        Assert.Empty(Select(AtOrigin(new VisibilityRange { StandsIn = new DistanceFade(8f, 16f) }), rules));
        Assert.Empty(Select(AtOrigin(new VisibilityRange { GivesWay = new DistanceFade(2f, 14f) }), rules));
        Assert.Equal(0f, Assert.Single(Select(AtOrigin(new VisibilityRange { StandsIn = new DistanceFade(2f, 14f) }), rules)).Dither);
    }

    [Fact]
    public void A_view_counts_the_draws_it_leaves_out_for_the_frames_smallest_size()
    {
        var measured = new DrawBalls();
        DrawItem[] draws = [AtOrigin(default), AtOrigin(default), AtOrigin(default, DrawMarks.AlwaysDrawn)];
        measured.Measure(draws, Ball(), fades: Rules());
        var selected = new DrawItem[6];

        int kept = DrawSelection.Select(View() with { SmallestPixels = 200f }, draws, measured, selected, out var left);

        Assert.Equal((1, 2), (kept, left.TooSmall));
    }

    [Fact]
    public void The_draws_left_out_are_counted_by_why()
    {
        var measured = new DrawBalls();
        DrawItem[] draws =
        [
            AtOrigin(default),
            AtOrigin(new VisibilityRange { GivesWay = new DistanceFade(2f, 8f) }),
            AtOrigin(new VisibilityRange { StandsIn = new DistanceFade(20f, 30f) }),
            AtOrigin(new VisibilityRange { SmallestPixels = 200f }),
            AtOrigin(new VisibilityRange { Shadows = new DistanceFade(2f, 8f) }),
            AtOrigin(default) with { Fade = new DistanceFade(2f, 8f) },
        ];

        measured.Measure(draws, Ball(), fades: Rules());

        Assert.Equal(new RangeCounts(TooFar: 3, TooSmall: 1, NoShadow: 1), measured.Keeps.Counts);
    }

    [Theory]
    [InlineData(-1f, "smallest size -1 must be 0 or more pixels.")]
    [InlineData(float.NaN, "smallest size NaN must be 0 or more pixels.")]
    public void A_smallest_size_below_0_has_a_problem_that_says_so(float pixels, string problem)
    {
        Assert.Equal(problem, VisibilityRange.Problem(new VisibilityRange { SmallestPixels = pixels }));
    }

    [Fact]
    public void A_backwards_distance_in_a_range_has_a_problem_that_names_it()
    {
        Assert.Equal(
            "shadow fade distance end 1 must not be before its start 2.",
            VisibilityRange.Problem(new VisibilityRange { Shadows = new DistanceFade(2f, 1f) }));
        Assert.Equal(
            "stand-in fade distance end 1 must not be before its start 2.",
            VisibilityRange.Problem(new VisibilityRange { StandsIn = new DistanceFade(2f, 1f) }));
        Assert.Equal(
            "swap fade distance end 1 must not be before its start 2.",
            VisibilityRange.Problem(new VisibilityRange { GivesWay = new DistanceFade(2f, 1f) }));
    }

    [Fact]
    public void A_draw_can_not_both_give_way_and_stand_in()
    {
        var both = new VisibilityRange { GivesWay = new DistanceFade(1f, 2f), StandsIn = new DistanceFade(1f, 2f) };

        Assert.Equal("range can't both give way to a stand-in and stand in for others.", VisibilityRange.Problem(both));
    }

    [Fact]
    public void A_swap_point_that_is_not_a_real_place_has_a_problem_that_says_so()
    {
        Assert.Equal(
            "swap point must be a real place, not infinite or NaN.",
            VisibilityRange.Problem(new VisibilityRange { SwapFrom = new Vector3(0f, float.NaN, 0f) }));
    }

    [Fact]
    public void A_range_with_sound_parts_has_no_problem()
    {
        var range = new VisibilityRange { SmallestPixels = 4f, Shadows = new DistanceFade(20f, 30f), GivesWay = new DistanceFade(80f, 100f) };

        Assert.Null(VisibilityRange.Problem(range));
    }

    [Fact]
    public void A_model_drawn_with_a_range_carries_it_to_its_draw_items()
    {
        var view = new View();
        view.Begin(0f);
        var content = new Content(new MemoryContent());
        var range = new VisibilityRange { SmallestPixels = 6f, Shadows = new DistanceFade(20f, 30f) };

        view.Model(1, ModelRef.Cube, Matrix4x4.Identity, new ModelOptions { Range = range });
        ref readonly var draw = ref view.Drawn[0];
        var shown = new DrawItem[1];
        DressedDraws.Dress(shown, in draw, default, [new BakeSphere(Vector3.Zero, 0.5f)],
            new DressContext(content, new BakeIdAreas(view.Indirect.BakedSpace, view.Indirect.PlacedBakedChunks, new BakeIdScratch())));

        Assert.Equal(range, draw.Range);
        Assert.Equal(range, shown[0].Range);
    }

    [Fact]
    public void A_model_drawn_with_a_range_that_has_a_problem_throws_and_says_why()
    {
        var view = new View();
        view.Begin(0f);
        var options = new ModelOptions { Range = new VisibilityRange { Shadows = new DistanceFade(2f, 1f) } };

        var exception = Assert.Throws<ArgumentException>(() => view.Model(7, ModelRef.Cube, Matrix4x4.Identity, options));

        Assert.StartsWith("Model 7's shadow fade distance end 1 must not be before its start 2.", exception.Message);
    }

    [Fact]
    public void An_entitys_model_carries_its_range_to_the_view()
    {
        var world = new World();
        var range = new VisibilityRange { GivesWay = new DistanceFade(40f, 50f) };
        world.Spawn(Transform.Identity, new Model(ModelRef.Cube, Range: range));
        var view = new View();
        view.Begin(0f);

        WorldFrame.Describe(view, world);

        Assert.Equal(range, Assert.Single(view.Drawn.ToArray()).Range);
    }
}
