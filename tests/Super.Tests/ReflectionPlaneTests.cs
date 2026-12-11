using Rendition;

namespace Super.Tests;

/// <summary>
/// Where the planar reflection's plane comes from: the view's own plane, a MirrorPlane component or the puddles, and
/// which of them wins, and what turns it off.
/// </summary>
public class ReflectionPlaneTests
{
    private static FrameView Frame(float? plane, float? puddles) => new()
    {
        Weather = new WeatherSettings { Puddles = puddles is { } level ? new PuddleSettings(level) : null },
        Extras = new FrameExtras { ReflectionPlane = plane is { } height ? new ReflectionPlane(height) : null },
    };

    [Fact]
    public void A_frame_with_no_plane_and_no_puddles_mirrors_nothing()
    {
        Assert.Null(PlanarStage.Plane(Frame(null, null), RenderEffects.None));
    }

    [Fact]
    public void Puddles_alone_mirror_at_their_level()
    {
        Assert.Equal(-0.045f, PlanarStage.Plane(Frame(null, -0.045f), RenderEffects.None)?.Height);
    }

    [Fact]
    public void The_views_own_plane_wins_over_the_puddles()
    {
        Assert.Equal(1.5f, PlanarStage.Plane(Frame(1.5f, -0.045f), RenderEffects.None)?.Height);
    }

    [Fact]
    public void Puddles_switched_off_set_no_plane_but_an_own_plane_stays()
    {
        Assert.Null(PlanarStage.Plane(Frame(null, -0.045f), RenderEffects.Puddles));
        Assert.Equal(1.5f, PlanarStage.Plane(Frame(1.5f, -0.045f), RenderEffects.Puddles)?.Height);
    }

    [Fact]
    public void Only_a_reflection_source_capture_keeps_its_region()
    {
        var region = new PlanarRegion(0.25f, 0.5f, 0.5f, 0.25f);
        var capture = new FrameView
        {
            Extras = new FrameExtras { ReflectionPlane = new ReflectionPlane(1.5f) { SourceCaptureHeight = 96, Region = region } },
        };
        var mirror = new FrameView { Extras = new FrameExtras { ReflectionPlane = new ReflectionPlane(1.5f) { Region = region } } };

        Assert.Equal(region, PlanarStage.Plane(capture, RenderEffects.None)?.Region);
        Assert.Null(PlanarStage.Plane(mirror, RenderEffects.None)?.Region);
        Assert.Equal(1.5f, PlanarStage.Plane(mirror, RenderEffects.None)?.Height);
    }

    [Fact]
    public void Planar_reflections_switched_off_mirror_nothing_even_with_a_plane()
    {
        Assert.Null(PlanarStage.Plane(Frame(1.5f, -0.045f), RenderEffects.PlanarReflections));
    }

    [Fact]
    public void The_plane_reaches_the_view_and_a_new_frame_starts_without_one()
    {
        var view = new View();
        view.Begin(0f);
        Assert.Null(view.Surroundings.ReflectionPlaneSettings);

        view.Surroundings.ReflectionPlane(0.25f);
        Assert.Equal(new ReflectionPlane(0.25f), view.Surroundings.ReflectionPlaneSettings);

        view.Begin(0f);
        Assert.Null(view.Surroundings.ReflectionPlaneSettings);
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void A_height_that_is_not_a_finite_number_is_refused(float height)
    {
        var view = new View();
        view.Begin(0f);

        var error = Assert.Throws<ArgumentOutOfRangeException>(() => view.Surroundings.ReflectionPlane(height));

        Assert.StartsWith("The reflection plane's height must be a number of metres.", error.Message);
        Assert.Equal("height", error.ParamName);
    }

    [Fact]
    public void A_reflection_source_capture_reaches_the_view_with_its_size_and_interval()
    {
        var view = new View();
        view.Begin(0f);

        view.Surroundings.CaptureReflectionSources(-0.5f, 96, refreshInterval: 3);

        Assert.Equal(new ReflectionPlane(-0.5f) { SourceCaptureHeight = 96, RefreshInterval = 3 }, view.Surroundings.ReflectionPlaneSettings);
    }

    [Theory]
    [InlineData(1, 1, "textureHeight")]
    [InlineData(96, 0, "refreshInterval")]
    public void A_reflection_source_capture_refuses_a_texture_under_two_pixels_or_an_interval_under_one_frame(
        int textureHeight, int refreshInterval, string parameter)
    {
        var view = new View();
        view.Begin(0f);

        var error = Assert.Throws<ArgumentOutOfRangeException>(
            () => view.Surroundings.CaptureReflectionSources(0f, textureHeight, refreshInterval));

        Assert.Equal(parameter, error.ParamName);
        Assert.Null(view.Surroundings.ReflectionPlaneSettings);
    }

    [Fact]
    public void A_reflection_source_capture_reaches_the_view_with_its_region()
    {
        var view = new View();
        view.Begin(0f);

        view.Surroundings.CaptureReflectionSources(-0.5f, 96, region: new PlanarRegion(0.25f, 0.5f, 0.5f, 0.25f));

        Assert.Equal(new PlanarRegion(0.25f, 0.5f, 0.5f, 0.25f), view.Surroundings.ReflectionPlaneSettings?.Region);
    }

    [Theory]
    [InlineData(0f, 0f, 0f, 0.5f)]
    [InlineData(0f, 0f, 0.5f, 0f)]
    [InlineData(-0.1f, 0f, 0.5f, 0.5f)]
    [InlineData(0.75f, 0f, 0.5f, 0.5f)]
    [InlineData(0f, 0.6f, 0.5f, 0.5f)]
    [InlineData(float.NaN, 0f, 0.5f, 0.5f)]
    public void A_reflection_source_capture_refuses_a_region_off_the_screen_or_without_a_size(
        float x, float y, float width, float height)
    {
        var view = new View();
        view.Begin(0f);

        var error = Assert.Throws<ArgumentOutOfRangeException>(
            () => view.Surroundings.CaptureReflectionSources(0f, 96, region: new PlanarRegion(x, y, width, height)));

        Assert.StartsWith("The region must lie inside the screen, in fractions from 0 to 1, and have a size.", error.Message);
        Assert.Equal("region", error.ParamName);
        Assert.Null(view.Surroundings.ReflectionPlaneSettings);
    }

    [Fact]
    public void A_reflection_source_capture_refuses_a_height_that_is_not_a_finite_number()
    {
        var view = new View();
        view.Begin(0f);

        var error = Assert.Throws<ArgumentOutOfRangeException>(() => view.Surroundings.CaptureReflectionSources(float.NaN, 96));

        Assert.StartsWith("The reflection plane's height must be a number of metres.", error.Message);
        Assert.Equal("height", error.ParamName);
    }

    [Fact]
    public void A_shader_that_does_not_copy_scene_color_marks_its_material_and_the_default_does_not()
    {
        var copying = new Surface { Shader = new SurfaceShader(new ShaderRef(0)) };
        var notCopying = new Surface { Shader = new SurfaceShader(new ShaderRef(0)) { CopiesSceneColor = false } };

        Assert.Equal(MaterialFlags.None, SurfaceMaterials.FlagsOf(copying) & MaterialFlags.NoSceneColorCopy);
        Assert.Equal(MaterialFlags.NoSceneColorCopy, SurfaceMaterials.FlagsOf(notCopying) & MaterialFlags.NoSceneColorCopy);
    }

    [Fact]
    public void The_newest_mirror_plane_component_sets_the_frames_plane()
    {
        var world = new World();
        var view = new View();
        world.Spawn(new MirrorPlane(0.1f));
        var pool = world.Spawn(new MirrorPlane(2f));

        view.Begin(0f);
        WorldFrame.Describe(view, world);
        Assert.Equal(new ReflectionPlane(2f), view.Surroundings.ReflectionPlaneSettings);

        world.Destroy(pool);
        view.Begin(0f);
        WorldFrame.Describe(view, world);
        Assert.Equal(new ReflectionPlane(0.1f), view.Surroundings.ReflectionPlaneSettings);
    }
}
