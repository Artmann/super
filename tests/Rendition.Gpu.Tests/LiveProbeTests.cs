using System.Numerics;

namespace Rendition.Gpu.Tests;

/// <summary>The light probes take on the colour of what is beside them, and only where light reaches it.</summary>
[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class LiveProbeTests(GpuFixture shared) : LiveProbeTestBase(shared)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_red_wall_beside_a_probe_tints_it_red(bool traced)
    {
        var (red, mostUpdated) = Settled(
            traced, gpu => ProbeScenes.RedWall(gpu, lightIsSpot: false), new Vector3(0.7f, 0.3f, 0f), Vector3.UnitX);
        var (white, _) = Settled(
            traced, gpu => ProbeScenes.RedWall(gpu, lightIsSpot: false, wallIsWhite: true), new Vector3(0.7f, 0.3f, 0f), Vector3.UnitX);

        Assert.True(red.X > 0.01f, $"The red wall gave {red}.");
        Assert.True(red.X > 2f * red.Y && red.X > 2f * red.Z, $"The red wall gave {red}.");
        Assert.True(white.X > 0.01f && white.X < 1.2f * white.Y, $"The white wall gave {white}.");
        if (traced)
        {
            // Only the traced path updates more probes a frame than rasterizing can.
            Assert.True(mostUpdated > ProbeBudget.For(ProbeQuality.High).Raster, $"At most {mostUpdated} probes were updated in a frame.");
        }
    }

    // Walls without holes are drawn with a pipeline that never cuts any, so a wall with holes must still get its own.
    [Fact]
    public void A_red_wall_cut_away_whole_does_not_tint_the_probe()
    {
        var point = new Vector3(0.7f, 0.3f, 0f);
        var (cut, _) = Settled(false, ProbeScenes.CutAwayWall, point, Vector3.UnitX);
        var (white, _) = Settled(false, gpu => ProbeScenes.RedWall(gpu, lightIsSpot: false, wallIsWhite: true), point, Vector3.UnitX);

        Assert.True(cut.Y > 0.001f, $"Without the wall the probe read {cut}.");
        Assert.True(cut.X < 1.2f * cut.Y, $"Without the wall the probe read {cut}, red, as if the wall were there.");
        Assert.True(cut.X < 0.9f * white.X, $"Without the wall the probe read {cut}, as much as with a white one, {white}.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_white_wall_drawn_with_a_red_tint_tints_the_probe_red(bool traced)
    {
        var (tinted, _) = Settled(traced, ProbeScenes.TintedWall, new Vector3(0.7f, 0.3f, 0f), Vector3.UnitX);

        Assert.True(tinted.X > 0.01f, $"The tinted wall gave {tinted}.");
        Assert.True(tinted.X > 2f * tinted.Y && tinted.X > 2f * tinted.Z, $"The tinted wall gave {tinted}.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_spot_light_lights_the_probe_only_inside_its_cone(bool traced)
    {
        using var probes = Open(traced);
        var scene = probes.Scene(gpu => ProbeScenes.RedWall(gpu, lightIsSpot: true));
        Settle(probes.Gpu, scene);

        // Facing down, each reads the floor under it. The spot's 30° cone reaches 0.9 m from the origin on the floor,
        // so (0, 0, -1.5), 45° off its axis, is outside it; a point light would light it a third as brightly.
        var samples = probes.Gpu.Renderer.FrameDrawer.ProbeTests.SampleIrradiance(
        [
            (new Vector3(0f, 0.3f, 0f), -Vector3.UnitY),
            (new Vector3(0f, 0.3f, -1.5f), -Vector3.UnitY),
        ]);

        Assert.True(samples[0].X > 0.01f, $"Inside the cone the probes read {samples[0]}.");
        Assert.True(samples[1].X >= 0f, $"Outside the cone the probes read {samples[1]}.");
        Assert.True(samples[0].X >= 10f * samples[1].X, $"Inside the cone {samples[0]}, outside it {samples[1]}.");
        Assert.Equal(0, probes.NewValidationErrors);
    }
}
