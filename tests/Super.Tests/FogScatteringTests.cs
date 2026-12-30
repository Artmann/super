using System.Globalization;
using System.Numerics;
using Rendition;
using Rendition.Passes;
using Super.Testing;

namespace Super.Tests;

/// <summary>
/// Fog scattering: its setting's range and what a frame's passes are told.
/// </summary>
public class FogScatteringTests
{
    [Theory]
    [InlineData(1.5f, "1.5")]
    [InlineData(-0.25f, "-0.25")]
    [InlineData(float.NaN, "NaN")]
    public void Scattering_outside_0_to_1_is_refused(float scattering, string shown)
    {
        var original = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("sv-SE");
        try
        {
            var view = new View();

            var error = Assert.Throws<ArgumentOutOfRangeException>(
                () => view.Surroundings.Sky(new SkySettings { Fog = new FogSettings(0.01f) { Scattering = scattering } }));

            Assert.StartsWith(
                $"The fog's scattering must be from 0, which leaves what's behind it sharp, to 1, but it is {shown}.",
                error.Message);
            Assert.Null(view.Surroundings.SkySettings);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(1f)]
    public void Scattering_at_either_end_of_its_range_is_taken(float scattering)
    {
        var view = new View();

        view.Surroundings.Sky(new SkySettings { Fog = new FogSettings(0.01f) { Scattering = scattering } });

        Assert.Equal(scattering, view.Surroundings.SkySettings!.Value.Fog.Scattering);
    }

    [Theory]
    [InlineData(0f, 0.02f, 48f)]
    [InlineData(float.NaN, 0.02f, 48f)]
    [InlineData(0.5f, 0f, 0f)]
    public void Nothing_scatters_without_a_strength_or_without_fog(float scattering, float fog, float volumetric)
    {
        Assert.Null(FogScatterConstants.For(new FogSettings { Scattering = scattering }, fog, volumetric));
    }

    [Theory]
    [InlineData(0.5f, 0.02f, 0f, 0.5f)]
    [InlineData(0.5f, 0f, 48f, 0.5f)] // Only fog volumes, which live in the volumetric fog.
    [InlineData(3f, 0.02f, 0f, 1f)]
    public void Plain_or_volumetric_fog_scatters_by_its_strength_up_to_1(float scattering, float fog, float volumetric, float expected)
    {
        var constants = FogScatterConstants.For(new FogSettings { Scattering = scattering }, fog, volumetric);

        Assert.Equal(expected, constants!.Value.Strength);
    }

    [Fact]
    [Trait("Needs", "GPU")]
    [Trait("Speed", "Slow")]
    public void The_graphics_switch_keeps_the_picture_sharp()
    {
        using var window = OperatingSystem.IsMacOS() ? null : new OsWindow(new WindowSetup("Fog scattering test", 64, 64) { Hidden = true });
        using var scene = new SceneRenderer(new RendererOptions
        {
            Surface = window is null ? RendererSurface.Headless : RendererSurface.Window(window.Handle),
            Width = 64,
            Height = 64,
            DisableRayTracing = true,
        });
        var content = new Content(new MemoryContent());
        var graphics = new Graphics();

        // The middle of a small dark cube far off in the fog, which scattering lights from the bright background round it.
        int sharp = Shot(0f);
        int scattered = Shot(1f);
        graphics.Atmosphere.FogScattering = false;
        int switchedOff = Shot(1f);

        Assert.True(scattered > sharp + 10, $"Scattering took the cube from {sharp} to only {scattered}.");
        // The dither moves every frame, so a pixel may round the other way.
        Assert.InRange(switchedOff, sharp - 2, sharp + 2);

        int Shot(float scattering)
        {
            var view = new View();
            view.Camera(new Vector3(0f, 0f, 20f), Vector3.Zero);
            view.Surroundings.Background(new Vector3(0.8f));
            view.Surroundings.Sky(new SkySettings { Fog = new FogSettings(0.05f) { VolumetricDistance = 0f, Scattering = scattering } });
            view.Model(1, ModelRef.Cube, Matrix4x4.CreateScale(2f), new ModelOptions { Color = Vector3.Zero });
            RendererGraphics.Apply(scene, graphics, hidden: true);
            byte[] pixels = scene.Capture(view, content, 64, 64, 0f, out int width, out int height);
            return pixels[((height / 2 * width) + (width / 2)) * 4];
        }
    }

    // One halving more for twice the height, so the blur covers the same share of the picture.
    [Theory]
    [InlineData(540, 5)]
    [InlineData(1080, 6)]
    [InlineData(1, 2)]
    [InlineData(100_000, 8)]
    public void The_blur_halves_a_taller_picture_more_times(int height, int levels)
    {
        Assert.Equal(levels, FogScatterPass.LevelsFor(height));
    }
}
