using System.Globalization;
using System.Numerics;
using Rendition;

namespace Super.Tests;

/// <summary>A model's own simpler levels: which show at a distance, how they cross-fade, and what can't go with them.</summary>
public sealed class ModelLevelTests
{
    private static readonly Vector3 Eye = new(0f, 0f, 10f);

    private static readonly Matrix4x4 Camera =
        Matrix4x4.CreateLookAt(Eye, Vector3.Zero, Vector3.UnitY)
        * Projection.PerspectiveInfiniteReversedZ(MathF.PI / 2f, 1f, 0.1f);

    private static readonly ModelRef Near = new(1);
    private static readonly ModelRef Far = new(2);
    private static readonly ModelRef Distant = new(3);

    // Far swaps in from 5 to 15 metres, Distant from 40 to 50.
    private static readonly ModelLevel[] Levels =
    [
        new(Far, new DistanceFade(5f, 15f)),
        new(Distant, new DistanceFade(40f, 50f)),
    ];

    private static FadeRules Rules(bool smooth = true, bool levels = true) => new(Eye, smooth)
    {
        Ranges = new RangeRules(500f, 0f) { LevelsOff = !levels },
    };

    // The share the renderer keeps of a draw at the origin, 10 m from the eye, or null when it's left out.
    private static float? Kept(VisibilityRange range, FadeRules rules)
    {
        var draw = new DrawItem { IndexCount = 300, Transform = Matrix4x4.Identity, Detail = new DetailHandle(1), Range = range };
        var selected = new DrawItem[2];
        int count = Picking.Select(
            new DetailView(Camera, Eye, 500f, 0f, 1f), [draw], [default, new PartDetail(Vector3.Zero, 1f, [])], selected, fades: rules);
        return count == 0 ? null : selected[0].Dither;
    }

    [Fact]
    public void Halfway_through_a_swap_the_level_going_out_keeps_half_and_the_one_coming_in_the_other_half()
    {
        Assert.Equal(0.5f, Kept(new VisibilityRange { LevelOut = new DistanceFade(5f, 15f) }, Rules())!.Value, 1e-5f);
        Assert.Equal(-0.5f, Kept(new VisibilityRange { LevelIn = new DistanceFade(5f, 15f) }, Rules())!.Value, 1e-5f);
    }

    [Fact]
    public void A_middle_level_is_whole_between_its_swaps_and_left_out_before_and_after_them()
    {
        Assert.Equal(0f, Kept(new VisibilityRange { LevelIn = new DistanceFade(2f, 6f), LevelOut = new DistanceFade(20f, 30f) }, Rules()));
        Assert.Null(Kept(new VisibilityRange { LevelIn = new DistanceFade(20f, 30f), LevelOut = new DistanceFade(40f, 50f) }, Rules()));
        Assert.Null(Kept(new VisibilityRange { LevelIn = new DistanceFade(1f, 2f), LevelOut = new DistanceFade(3f, 6f) }, Rules()));
    }

    [Fact]
    public void A_middle_level_partway_out_keeps_its_share_from_the_near_end_of_the_noise()
    {
        Assert.Equal(0.5f, Kept(new VisibilityRange { LevelIn = new DistanceFade(2f, 4f), LevelOut = new DistanceFade(5f, 15f) }, Rules())!.Value, 1e-5f);
    }

    [Fact]
    public void With_simpler_models_off_the_model_stays_and_its_levels_are_never_drawn()
    {
        var rules = Rules(levels: false);

        Assert.Equal(0f, Kept(new VisibilityRange { LevelOut = new DistanceFade(2f, 8f) }, rules));
        Assert.Null(Kept(new VisibilityRange { LevelIn = new DistanceFade(2f, 8f) }, rules));
    }

    [Fact]
    public void With_fades_off_a_level_swap_is_a_cut_at_its_middle()
    {
        var rules = Rules(smooth: false);

        // 10 m away: before the middle of 8 to 16.
        Assert.Equal(0f, Kept(new VisibilityRange { LevelOut = new DistanceFade(8f, 16f) }, rules));
        Assert.Null(Kept(new VisibilityRange { LevelIn = new DistanceFade(8f, 16f) }, rules));
    }

    [Theory]
    [InlineData(0f, new[] { 0 })]
    [InlineData(5f, new[] { 0, 1 })]
    [InlineData(10f, new[] { 0, 1 })]
    [InlineData(15.5f, new[] { 1 })]
    [InlineData(45f, new[] { 1, 2 })]
    [InlineData(900f, new[] { 2 })]
    public void Only_the_levels_whose_swaps_reach_a_distance_show_there(float distance, int[] shown)
    {
        var showing = Enumerable.Range(0, Levels.Length + 1).Where(level => ModelLevels.Shows(Levels, level, distance)).ToArray();

        Assert.Equal(shown, showing);
    }

    [Theory]
    [InlineData(0f, 0)]
    [InlineData(9.9f, 0)]
    [InlineData(10f, 1)]
    [InlineData(44f, 1)]
    [InlineData(46f, 2)]
    public void The_nearest_level_is_the_last_one_past_the_middle_of_its_swap(float distance, int nearest)
    {
        Assert.Equal(nearest, ModelLevels.Nearest(Levels, distance));
    }

    [Fact]
    public void Each_level_draws_its_own_model_whole_with_the_swaps_either_side_measured_from_where_the_model_stands()
    {
        var place = new Vector3(3f, 0f, 4f);
        var meshes = new MeshMask(Near.Index, 2, [0]);
        var draw = new ModelDraw(5, Near, Matrix4x4.CreateTranslation(place), null, Meshes: meshes,
            Range: new VisibilityRange { SmallestPixels = 4f }, Levels: Levels);

        var near = ModelLevels.Level(in draw, Levels, 0);
        var middle = ModelLevels.Level(in draw, Levels, 1);
        var last = ModelLevels.Level(in draw, Levels, 2);

        Assert.Equal((Near, meshes), (near.Model, near.Meshes));
        Assert.Equal((Far, (MeshMask?)null), (middle.Model, middle.Meshes));
        Assert.Equal(Distant, last.Model);
        Assert.Equal(new VisibilityRange { SmallestPixels = 4f, LevelOut = Levels[0].Swap, SwapFrom = place }, near.Range);
        Assert.Equal(new VisibilityRange { SmallestPixels = 4f, LevelIn = Levels[0].Swap, LevelOut = Levels[1].Swap, SwapFrom = place }, middle.Range);
        Assert.Equal(new VisibilityRange { SmallestPixels = 4f, LevelIn = Levels[1].Swap, SwapFrom = place }, last.Range);
        Assert.Null(middle.Levels);
        Assert.Equal(5, middle.Key);
    }

    [Fact]
    public void Levels_that_overlap_have_a_problem_that_says_where_in_invariant_numbers_under_swedish_culture()
    {
        ModelLevel[] overlapping = [new(Far, new DistanceFade(5f, 15.5f)), new(Distant, new DistanceFade(12.5f, 20f))];
        var original = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("sv-SE");
        try
        {
            Assert.Equal("level 2 swaps in from 12.5, before level 1 has swapped in at 15.5.", ModelLevels.Problem(overlapping));
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Fact]
    public void A_level_with_a_backwards_swap_has_a_problem_that_names_it()
    {
        Assert.Equal(
            "level 1 fade distance end 1 must not be before its start 2.",
            ModelLevels.Problem([new ModelLevel(Far, new DistanceFade(2f, 1f))]));
    }

    [Fact]
    public void A_range_that_fades_out_before_it_has_faded_in_has_a_problem()
    {
        var range = new VisibilityRange { LevelIn = new DistanceFade(10f, 20f), LevelOut = new DistanceFade(15f, 30f) };

        Assert.Equal("level fades out from 15, before it has faded in at 20.", VisibilityRange.Problem(range));
    }

    [Fact]
    public void A_range_can_not_swap_levels_and_swap_with_a_stand_in()
    {
        var range = new VisibilityRange { LevelOut = new DistanceFade(1f, 2f), GivesWay = new DistanceFade(1f, 2f) };

        Assert.Equal("range can't both swap with a stand-in and swap levels.", VisibilityRange.Problem(range));
    }

    [Theory]
    [MemberData(nameof(Clashes))]
    public void A_model_with_levels_and_something_they_cannot_go_with_throws_and_says_what(ModelOptions options, bool posed, string clash)
    {
        var exception = Assert.Throws<ArgumentException>(() => (options with { Levels = Levels }).Check(7, posed, "options"));

        Assert.StartsWith($"Model 7 has levels, so it can't also have {clash}. Draw it without one of them.", exception.Message);
    }

    public static TheoryData<ModelOptions, bool, string> Clashes => new()
    {
        { new ModelOptions { Range = new VisibilityRange { StandsIn = new DistanceFade(1f, 2f) } }, false, "a swap with a merged stand-in" },
        { new ModelOptions { Range = new VisibilityRange { LevelIn = new DistanceFade(1f, 2f) } }, false, "level swaps in its range" },
        { new ModelOptions(), true, "a pose" },
        { new ModelOptions { Static = true }, false, "Static" },
        { new ModelOptions { Grass = new Grass(new GrassSettings()) }, false, "grass" },
    };

    [Fact]
    public void A_model_drawn_with_overlapping_levels_throws_and_says_why()
    {
        var view = new View();
        view.Begin(0f);
        var options = new ModelOptions { Levels = [new(ModelRef.Sphere, new DistanceFade(5f, 15f)), new(ModelRef.Cube, new DistanceFade(10f, 20f))] };

        var exception = Assert.Throws<ArgumentException>(() => view.Model(7, ModelRef.Cube, Matrix4x4.Identity, options));

        Assert.StartsWith("Model 7's level 2 swaps in from 10, before level 1 has swapped in at 15.", exception.Message);
    }

    [Fact]
    public void A_level_that_is_not_a_model_throws()
    {
        var view = new View();
        view.Begin(0f);
        var options = new ModelOptions { Levels = [new(new ModelRef(-1000), new DistanceFade(5f, 15f))] };

        var exception = Assert.Throws<ArgumentException>(() => view.Model(7, ModelRef.Cube, Matrix4x4.Identity, options));

        Assert.StartsWith("Model -1000 is not a built-in shape.", exception.Message);
    }

    [Fact]
    public void An_entitys_model_carries_its_levels_to_the_view()
    {
        var world = new World();
        world.Spawn(Transform.Identity, new Model(ModelRef.Cube, Levels: [new(ModelRef.Sphere, new DistanceFade(40f, 50f))]));
        var view = new View();
        view.Begin(0f);

        WorldFrame.Describe(view, world);

        var levels = Assert.Single(view.Drawn.ToArray()).Levels;
        Assert.Equal(new ModelLevel(ModelRef.Sphere, new DistanceFade(40f, 50f)), Assert.Single(levels!));
    }

    [Fact]
    public void A_model_with_no_levels_is_drawn_without_any()
    {
        var view = new View();
        view.Begin(0f);

        view.Model(1, ModelRef.Cube, Matrix4x4.Identity, new ModelOptions { Levels = [] });

        Assert.Null(view.Drawn[0].Levels);
    }
}
