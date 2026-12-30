using System.Numerics;

namespace Rendition.Gpu.Tests;

/// <summary>The light probes in rooms and behind walls, water and glass: what light gets in, and how it bounces.</summary>
[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class LiveProbeRoomTests(GpuFixture shared) : LiveProbeTestBase(shared)
{
    [Fact]
    public void Fog_in_a_closed_room_is_not_lit_by_the_sky()
    {
        using var probes = Open(traced: true);
        var gpu = probes.Gpu;
        var scene = probes.Scene(ProbeScenes.DarkClosedBox);
        Settle(gpu, scene);

        // The box's walls are nearly black, so the fog's own light is what it adds to the picture.
        float withProbes = FogLight(gpu, scene, RenderEffects.None);
        float withSky = FogLight(gpu, scene, RenderEffects.LightProbes);

        Assert.True(withSky > 20f, $"Lit by the sky the fog only added {withSky:F1}, so the check proves nothing.");
        Assert.True(
            withProbes < withSky * 0.1f,
            $"In the closed box the fog added {withProbes:F1} with the probes, against {withSky:F1} lit by the sky.");
        Assert.Equal(0, probes.NewValidationErrors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_closed_box_reads_black_under_a_bright_sky(bool traced)
    {
        using var probes = Open(traced);
        var scene = probes.Scene(ProbeScenes.ClosedBox);
        Settle(probes.Gpu, scene);

        var samples = probes.Gpu.Renderer.FrameDrawer.ProbeTests.SampleIrradiance(
        [
            (new Vector3(0.2f, 0.2f, 0.2f), Vector3.UnitY),
            (new Vector3(3f, 0.5f, 0f), Vector3.UnitX),
        ]);

        // At least 0 on every channel: -1 would mean no probe could tell, and the lighting would use the bright sky.
        var inside = samples[0];
        Assert.True(inside.X >= 0f && inside.Y >= 0f && inside.Z >= 0f, $"Inside the box the probes read {inside}.");
        Assert.True(inside.X < 0.01f && inside.Y < 0.01f && inside.Z < 0.01f, $"Inside the box the probes read {inside}.");
        Assert.True(samples[1].X > 1f, $"Outside the box the probes read {samples[1]}.");
        Assert.Equal(0, probes.NewValidationErrors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void With_no_sky_a_probe_in_the_open_reads_the_light_it_would_get_with_no_probe(bool traced)
    {
        // Only a cube too far off to see, as an empty scene makes no probes, a sky of (0.4, 0.6, 1) all the way round at
        // 0.8, and a dim grey background like Super's. Where
        // no probe can tell, a surface is lit by the sky times its intensity, (0.32, 0.48, 0.8), so a probe that sees
        // only sky must read that too, and not the background.
        using var probes = Open(traced);
        var (vertices, indices) = TestMeshes.Cube();
        var scene = probes.Scene(gpu => new ProbeScene(
            [gpu.Renderer.Assets.CreateDrawItem(vertices, indices, gpu.Matte) with { Transform = Matrix4x4.CreateTranslation(0f, 0f, 10_000f) }],
            [], new Vector3(0.4f, 0.6f, 1f), SkyIntensity: 0.8f, Background: new Vector3(0.15f, 0.16f, 0.18f)));
        Settle(probes.Gpu, scene);

        var expected = new Vector3(0.32f, 0.48f, 0.8f);
        var samples = probes.Gpu.Renderer.FrameDrawer.ProbeTests.SampleIrradiance(
        [
            (new Vector3(0.2f, 0.2f, 0.2f), Vector3.UnitY),
            (new Vector3(0.2f, 0.2f, 0.2f), -Vector3.UnitY),
            (new Vector3(1.3f, 0.7f, -0.4f), Vector3.UnitX),
        ]);

        foreach (var sample in samples)
        {
            var error = Vector3.Abs(sample - expected) / expected;
            Assert.True(
                error.X < 0.05f && error.Y < 0.05f && error.Z < 0.05f,
                $"Probes in the open read {string.Join(", ", samples)}, not {expected}.");
        }

        Assert.Equal(0, probes.NewValidationErrors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_probe_inside_a_solid_box_is_left_out(bool traced)
    {
        using var probes = Open(traced);
        var gpu = probes.Gpu;
        var scene = probes.Scene(ProbeScenes.SolidBox);
        Settle(gpu, scene);

        // Every probe inside the box sees only the backs of its faces, so none of them counts. What is left is either
        // nothing (-1) or the coarser cascades' probes outside the box: their weights through it are tiny, but the
        // lookup normalizes by the total, so they read as the sky. A probe inside taken as real would read black.
        float spacing = ProbeCascades.Layouts(ProbeQuality.High)[2].Spacing;
        Assert.True(spacing > 1.1f, $"Cascade 2's probes are {spacing} m apart, inside the box.");

        var inside = gpu.Renderer.FrameDrawer.ProbeTests.SampleIrradiance([(new Vector3(0.2f, 0.2f, 0.2f), Vector3.UnitY)])[0];

        Assert.True(inside == new Vector3(-1f) || inside.X > 1f, $"Inside the solid box the probes read {inside}.");
        Assert.Equal(0, probes.NewValidationErrors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_white_room_lit_by_one_light_settles_and_does_not_grow(bool traced)
    {
        using var probes = Open(traced);
        var gpu = probes.Gpu;
        var scene = probes.Scene(ProbeScenes.WhiteRoom);
        Settle(gpu, scene);
        if (traced)
        {
            // Traced probes settle in a few dozen frames, before any bounce has built up, and the bounce then takes a
            // few dozen refreshes to fill in. It is let finish first, so the readings below can tell a probe that keeps
            // growing from one still filling in.
            Bounce(gpu, scene, traced);
        }

        var centre = new Vector3(0.2f, 1.3f, 0.2f);
        var readings = new List<float>();
        for (int frame = 0; frame <= 500; frame++)
        {
            if (frame % 50 == 0)
            {
                readings.Add(gpu.Renderer.FrameDrawer.ProbeTests.SampleIrradiance([(centre, Vector3.UnitY)])[0].X);
            }

            Render(gpu, scene, Vector3.Zero);
        }

        // 128 rays a probe are noisier than six rasterized faces, so the traced readings may wander a little more.
        float tolerance = traced ? 0.05f : 0.02f;
        Assert.True(readings[0] > 0.01f, $"The room's centre read {readings[0]}.");
        float last = readings[^1];
        float before = readings[^2];
        Assert.True(MathF.Abs(last - before) <= tolerance * before, $"The readings were {string.Join(", ", readings)}.");
        Assert.All(readings, reading => Assert.True(reading <= 2f * readings[0], $"The readings were {string.Join(", ", readings)}."));
        Assert.Equal(0, probes.NewValidationErrors);
    }

    [Fact]
    public void A_traced_room_gets_most_of_its_bounce_within_a_few_refreshes()
    {
        using var probes = Open(traced: true);
        var gpu = probes.Gpu;
        var scene = probes.Scene(ProbeScenes.WhiteRoom);
        Settle(gpu, scene);

        // The first capture sees the walls lit only by the lamp; each refresh after it adds another bounce.
        var centre = new Vector3(0.2f, 1.3f, 0.2f);
        float first = gpu.Renderer.FrameDrawer.ProbeTests.SampleIrradiance([(centre, Vector3.UnitY)])[0].X;
        const int Refreshes = 12;
        for (int round = 0; round < Refreshes; round++)
        {
            gpu.Renderer.FrameDrawer.ProbeTests.MarkDirty(new Vector3(0f, 1.5f, 0f), 2.8f);
            Settle(gpu, scene);
        }

        float early = gpu.Renderer.FrameDrawer.ProbeTests.SampleIrradiance([(centre, Vector3.UnitY)])[0].X;
        Bounce(gpu, scene, traced: true);
        float full = gpu.Renderer.FrameDrawer.ProbeTests.SampleIrradiance([(centre, Vector3.UnitY)])[0].X;

        // Moving a quarter of the way each refresh, 12 refreshes gave about 40% of the bounce, and 80% took about 40.
        Assert.True(full > 2f * first, $"The first capture read {first}, the filled-in room {full}.");
        Assert.True(early - first >= 0.7f * (full - first),
            $"The first capture read {first}, after {Refreshes} refreshes {early}, and the filled-in room {full}.");
        Assert.Equal(0, probes.NewValidationErrors);
    }

    [Fact]
    public void A_traced_probe_lit_by_a_small_bright_emitter_wanders_by_under_5_percent()
    {
        // A light seen by only a few of a probe's 128 rays changes its tile's mean by far more than the snap from one
        // update to the next, by noise alone. The blend must not take that noise whole.
        float emitter = Spread(ProbeScenes.DarkRoomWithEmitter);

        Assert.True(emitter <= 0.05f, $"Over 20 updates the probe under the emitter wandered by {emitter:P1}.");
    }

    // How much the probe at (0, 1.5, 0), facing up, wanders over 20 traced updates once its room has filled in: the
    // standard deviation of its readings as a share of their mean.
    private float Spread(Func<GpuFixture, ProbeScene> make)
    {
        using var probes = Open(traced: true);
        var gpu = probes.Gpu;
        var scene = probes.Scene(make);
        Settle(gpu, scene);
        Bounce(gpu, scene, traced: true);

        var probe = new Vector3(0f, 1.5f, 0f);
        var readings = new List<float>();
        for (int update = 0; update < 20; update++)
        {
            gpu.Renderer.FrameDrawer.ProbeTests.MarkDirty(new Vector3(0f, 1.5f, 0f), 2.8f);
            Settle(gpu, scene);
            readings.Add(Luminance(gpu.Renderer.FrameDrawer.ProbeTests.SampleIrradiance([(probe, Vector3.UnitY)])[0]));
        }

        Assert.Equal(0, probes.NewValidationErrors);
        float mean = readings.Average();
        Assert.True(mean > 0.01f, $"The probe read {string.Join(", ", readings)}.");
        float variance = readings.Sum(r => (r - mean) * (r - mean)) / (readings.Count - 1);
        return MathF.Sqrt(variance) / mean;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Under_water_the_sunlit_floor_bounces_less_red_than_blue(bool traced)
    {
        // Facing down, each reads the floor under it, lit only by the sun.
        var point = new Vector3(0.2f, 0.3f, 0.2f);
        var (dry, _) = Settled(traced, gpu => ProbeScenes.SunlitFloor(gpu, underwater: false), point, -Vector3.UnitY);
        var (wet, _) = Settled(traced, gpu => ProbeScenes.SunlitFloor(gpu, underwater: true), point, -Vector3.UnitY);

        // 5 m of this water keeps about 10% of the red and 80% of the blue.
        Assert.True(dry.X > 0.01f, $"In air the probes read {dry}.");
        Assert.True(MathF.Abs(dry.X - dry.Z) <= 0.05f * dry.X, $"In air the white floor gave {dry}.");
        Assert.True(wet.Z > 0.5f * dry.Z, $"In air the probes read {dry}, under water {wet}.");
        Assert.True(wet.X < 0.25f * wet.Z, $"In air the probes read {dry}, under water {wet}.");
    }

    // A square held to one side of the floor, which its vertex part moves to hang between it and the sun. Probes see it
    // where its mesh is, so their sun map must too, and the floor they read stays lit.
    [Fact]
    public void A_vertex_part_s_movement_casts_nothing_in_the_probes_sun_map()
    {
        var point = new Vector3(0.2f, 0.3f, 0.2f);
        var (clear, _) = Settled(false, gpu => ProbeScenes.SunlitFloor(gpu, underwater: false, sunShadows: true), point, -Vector3.UnitY);
        var (moved, _) = Settled(
            false,
            gpu => ProbeScenes.WithMovedSquare(gpu, ProbeScenes.SunlitFloor(gpu, underwater: false, sunShadows: true)),
            point,
            -Vector3.UnitY);

        Assert.True(clear.X > 0.01f, $"The probes read {clear}.");
        Assert.True(moved.X > 0.9f * clear.X, $"The probes read {clear} without the square and {moved} with it.");
    }

    [Fact]
    public void Traced_and_rasterized_probes_agree_on_a_simple_room()
    {
        (Vector3 Point, Vector3 Normal)[] points =
        [
            (new Vector3(0.2f, 1.3f, 0.2f), Vector3.UnitY),
            (new Vector3(0.2f, 1.3f, 0.2f), -Vector3.UnitY),
            (new Vector3(0.7f, 1.3f, 0.2f), Vector3.UnitX),
            (new Vector3(-0.7f, 1.3f, -0.7f), -Vector3.UnitZ),
            // Up here it reads the probes at y = 3, which sit 5 cm under the ceiling, as the outer probes sit 5 cm
            // from each wall: a rasterized face must not see through a surface that close.
            (new Vector3(0.2f, 2.5f, 0.2f), Vector3.UnitY),
        ];

        var rasterized = Converged(traced: false, points);
        var traced = Converged(traced: true, points);

        string report = string.Join("; ", points.Select((p, i) =>
            $"at {p.Point} facing {p.Normal} rasterized {Luminance(rasterized[i])}, traced {Luminance(traced[i])}"));
        for (int i = 0; i < points.Length; i++)
        {
            float r = Luminance(rasterized[i]);
            float t = Luminance(traced[i]);
            Assert.True(r > 0.01f, $"The rasterized probes read too little: {report}.");
            Assert.True(MathF.Abs(t - r) <= 0.05f * r, $"The two paths differ by more than 5%: {report}.");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_glass_pane_does_not_block_or_tint_the_probes(bool traced)
    {
        var point = new Vector3(0.7f, 0.3f, 0f);
        var (open, _) = Settled(traced, gpu => ProbeScenes.RedWall(gpu, lightIsSpot: false), point, Vector3.UnitX);
        var (glazed, _) = Settled(traced, ProbeScenes.RedWallBehindGlass, point, Vector3.UnitX);

        // The traced probes start again with the same rays, so the two match but for the pane.
        Assert.True(open.X > 0.01f, $"Without the pane the probes read {open}.");
        Assert.True(Vector3.Distance(open, glazed) <= 0.05f * open.Length(), $"Without the pane the probes read {open}, with it {glazed}.");
    }

    [Fact]
    public void Traced_shadow_rays_are_stopped_by_a_solid_pane_and_not_by_glass()
    {
        // Facing down, under the pane: the floor there is in the pane's shadow, and the rays see only the floor.
        var point = new Vector3(0.2f, 0.3f, 0.2f);
        var (open, _) = Settled(true, gpu => ProbeScenes.ShadedFloor(gpu, ProbeScenes.Pane.None), point, -Vector3.UnitY);
        var (solid, _) = Settled(true, gpu => ProbeScenes.ShadedFloor(gpu, ProbeScenes.Pane.Solid), point, -Vector3.UnitY);
        var (glass, _) = Settled(true, gpu => ProbeScenes.ShadedFloor(gpu, ProbeScenes.Pane.Glass), point, -Vector3.UnitY);

        Assert.True(open.X > 0.01f, $"Without the pane the probes read {open}.");
        Assert.True(solid.X < 0.5f * open.X, $"Without the pane the probes read {open}, under a solid one {solid}.");
        Assert.True(Vector3.Distance(open, glass) <= 0.05f * open.Length(), $"Without the pane the probes read {open}, under glass {glass}.");
    }

    [Fact]
    public void Traced_probes_are_not_lit_through_a_wall_by_a_light_out_of_view()
    {
        // Facing down, on the camera's side of the wall: the floor there is lit by the light only without the wall. The
        // light is out of view, so it has no shadow tile, and only a traced shadow ray can see the wall.
        var point = new Vector3(0.2f, 0.3f, 0.7f);
        var (open, _) = Settled(true, gpu => ProbeScenes.LightBehindWall(gpu, walled: false), point, -Vector3.UnitY);
        var (walled, _) = Settled(true, gpu => ProbeScenes.LightBehindWall(gpu, walled: true), point, -Vector3.UnitY);

        Assert.True(open.X > 0.01f, $"Without the wall the probes read {open}.");
        Assert.True(walled.X >= 0f && walled.X < 0.05f * open.X, $"Without the wall the probes read {open}, behind it {walled}.");
    }
}
