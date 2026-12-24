using System.Numerics;

namespace Rendition.Gpu.Tests;

/// <summary>
/// The light probes as they update a few a frame: each test renders a scene from <see cref="ProbeScenes"/> until the
/// probes round the camera have all been updated, and reads them back through the real lookup in probes.glsl. A test
/// of the rasterized path makes a renderer of its own without ray queries; a test of the traced path uses the shared
/// renderer, with its probes made anew.
/// </summary>
[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class LiveProbeTests(GpuFixture shared)
{
    private const int Size = 256;

    // Cascades 0 and 1 hold 32 by 16 by 32 probes each at High, and 32 are rasterized a frame, so they settle in about
    // 1,024 frames.
    private const int MaxFrames = 2000;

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

    // The browser has no multiview, so each face is drawn in a pass of its own, and the probes must see the same.
    [Fact]
    public void Drawn_a_face_a_pass_the_red_wall_tints_the_probe_as_much_as_in_one_pass()
    {
        var point = new Vector3(0.7f, 0.3f, 0f);
        var (once, _) = Settled(false, gpu => ProbeScenes.RedWall(gpu, lightIsSpot: false), point, Vector3.UnitX);
        var (faces, _) = Settled(false, gpu => ProbeScenes.RedWall(gpu, lightIsSpot: false), point, Vector3.UnitX, multiview: false);

        Assert.True(faces.X > 0.01f && faces.X > 2f * faces.Y, $"A face a pass the red wall gave {faces}.");
        Assert.True(Vector3.Distance(once, faces) < 0.02f * once.Length(), $"In one pass {once}, a face a pass {faces}.");
    }

    // Hamlet in the browser ran out of room for copies: each face wrote the scene's copies again.
    [Fact]
    public void Drawn_a_face_a_pass_a_scene_of_many_draws_fits_in_the_copies_it_made_room_for()
    {
        var (sample, _) = Settled(false, gpu => ProbeScenes.Pebbles(ProbeScenes.RedWall(gpu, lightIsSpot: false), 1500), new Vector3(0.7f, 0.3f, 0f), Vector3.UnitX, multiview: false);

        Assert.True(sample.X > 0.01f, $"The probe read {sample}.");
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

    [Fact]
    public void Scrolling_the_camera_keeps_the_probes_it_did_not_leave()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var scene = ProbeScenes.RedWall(gpu, lightIsSpot: false);
        Settle(gpu, scene);
        var point = new Vector3(0.7f, 0.3f, 0f);
        var before = gpu.Renderer.FrameDrawer.ProbeTests.SampleIrradiance([(point, Vector3.UnitX)])[0];

        Render(gpu, scene, new Vector3(0f, 0f, 1f));
        var after = gpu.Renderer.FrameDrawer.ProbeTests.SampleIrradiance([(point, Vector3.UnitX)])[0];

        Assert.True(before.X > 0.01f, $"Before the move the probes read {before}.");
        Assert.True(Vector3.Distance(before, after) <= 0.01f * before.Length(), $"Before the move {before}, after it {after}.");
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void No_frame_on_the_load_path_waits_for_probes()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var scene = ProbeScenes.RedWall(gpu, lightIsSpot: false);

        Render(gpu, scene, Vector3.Zero);

        Assert.InRange(gpu.Renderer.FrameParts.SceneLighting.LightProbes.UpdatesLastFrame, 1, ProbeBudget.For(ProbeQuality.High).Raster);
        Assert.False(gpu.Renderer.ProbesSettled);
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void Rasterized_probes_capture_many_batches_without_losing_the_gpu()
    {
        // Issue #341: drawing all six faces of a cube in one multiview pass lost the device on an NVIDIA GeForce RTX 4060
        // Ti once each probe drew about 50 batches. Archer without ray tracing lost it every run.
        using var gpu = new GpuFixture(disableRayTracing: true);
        Assert.True(gpu.Context.Abilities.Multiview, "This test needs a GPU with multiview.");
        var scene = ProbeScenes.MottledPebbles(gpu, ProbeScenes.RedWall(gpu, lightIsSpot: false), 64);

        for (int frame = 0; frame < 120; frame++)
        {
            Render(gpu, scene, Vector3.Zero);
        }

        Assert.True(gpu.Renderer.FrameParts.SceneLighting.LightProbes.UpdatesLastFrame > 0);
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void A_frame_stops_taking_probes_at_its_triangle_budget()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var scene = ProbeScenes.RedWall(gpu, lightIsSpot: false);

        // One triangle is less than any probe sees here, so only the first probe of each batch is drawn; the rest
        // stay uncaptured for a later frame rather than being marked as done.
        gpu.Renderer.FrameParts.SceneLighting.LightProbes.TrianglesPerFrame = 1;
        Render(gpu, scene, Vector3.Zero);
        int capped = gpu.Renderer.FrameParts.SceneLighting.LightProbes.UpdatesLastFrame;
        gpu.Renderer.FrameParts.SceneLighting.LightProbes.TrianglesPerFrame = Rendition.Passes.ProbeCapturePass.MaxTrianglesPerFrame;
        Render(gpu, scene, Vector3.Zero);

        Assert.Equal(1, capped);
        Assert.Equal(ProbeBudget.For(ProbeQuality.High).Raster, gpu.Renderer.FrameParts.SceneLighting.LightProbes.UpdatesLastFrame);
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void A_teleport_forgets_every_probe_of_the_finest_cascade()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var scene = ProbeScenes.RedWall(gpu, lightIsSpot: false);
        Settle(gpu, scene);
        var before = gpu.Renderer.FrameDrawer.ProbeTests.SampleIrradiance([(new Vector3(0.7f, 0.3f, 0f), Vector3.UnitX)])[0];

        // Cascade 0 is 32 probes 0.5 m apart, so 20 m is wider than its box and every one of its slots is new. The probes
        // round x = 16.7 take the slots the probes round x = 0.7 had, with the same weights, so if the slots kept their
        // tiles the red wall's light would read there unchanged. No probe is updated, so only the invalidation can clear them.
        gpu.Renderer.FrameParts.SceneLighting.LightProbes.UpdatesPaused = true;
        Render(gpu, scene, new Vector3(20f, 0f, 0f));
        var after = gpu.Renderer.FrameDrawer.ProbeTests.SampleIrradiance([(new Vector3(16.7f, 0.3f, 0f), Vector3.UnitX)])[0];

        Assert.True(before.X > 0.01f && before.X > 2f * before.Y, $"Before the teleport the probes read {before}.");
        Assert.True(Vector3.Distance(before, after) > 0.1f * before.Length(), $"Before the teleport {before}, after it {after}.");
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void The_reflection_lighting_hash_keeps_still_when_a_scroll_unsettles_the_probes()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var scene = ProbeScenes.RedWall(gpu, lightIsSpot: false);
        Render(gpu, scene, Vector3.Zero);
        int unsettled = gpu.Renderer.Reflections.LightingHash(View(scene, Vector3.Zero));
        Settle(gpu, scene);
        int settled = gpu.Renderer.Reflections.LightingHash(View(scene, Vector3.Zero));

        // Half a metre is one cell of cascade 0, so the move brings in a slab of new probes and the probes are no longer
        // settled; the reflections were captured with settled probes and must not be captured again for it.
        Render(gpu, scene, new Vector3(0.5f, 0f, 0f));
        Assert.False(gpu.Renderer.ProbesSettled);
        int scrolled = gpu.Renderer.Reflections.LightingHash(View(scene, new Vector3(0.5f, 0f, 0f)));

        Assert.NotEqual(unsettled, settled);
        Assert.Equal(settled, scrolled);
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void Scrolling_forgets_the_probes_it_left()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        gpu.Renderer.FrameDrawer.ProbeTests.Clear();
        gpu.Renderer.FrameParts.SceneLighting.LightProbes.UpdatesPaused = true;
        Render(gpu, new ProbeScene([], [], Vector3.Zero), Vector3.Zero);

        // Cascade 0 is 16 m across, so moving 4 m along x hands the slots of the probes round x = -6.3 to the probes
        // round x = 9.7. The move clears them, so they read as uncaptured rather than as the green written here.
        WriteAround(gpu, new Vector3(-6.3f, 0.3f, 0.2f), new Vector3(0f, 1f, 0f));

        // Surfaces read the cascades once a frame starts with one written, so a frame in place comes first.
        Render(gpu, new ProbeScene([], [], Vector3.Zero), Vector3.Zero);
        var written = gpu.Renderer.FrameDrawer.ProbeTests.SampleIrradiance([(new Vector3(-6.3f, 0.3f, 0.2f), Vector3.UnitY)])[0];
        Assert.True(Vector3.Distance(written, new Vector3(0f, 1f, 0f)) < 1e-3f, $"The written probes read {written}.");

        Render(gpu, new ProbeScene([], [], Vector3.Zero), new Vector3(4f, 0f, 0f));
        var moved = gpu.Renderer.FrameDrawer.ProbeTests.SampleIrradiance([(new Vector3(9.7f, 0.3f, 0.2f), Vector3.UnitY)])[0];

        Assert.True(moved.Y < 0.5f, $"The probes round x = 9.7 read {moved}.");
        Assert.Equal(0, gpu.ValidationErrors);
    }

    // The first update after the light goes out still sees what the probes round it kept of the old light, and with the
    // setting off it moves only halfway, so a window that rested after one would keep showing a light that is gone.
    [Fact]
    public void Drawn_on_demand_the_probes_lose_a_light_that_went_out_before_the_window_rests()
    {
        using var probes = Open(traced: false);
        var gpu = probes.Gpu;
        gpu.Renderer.DrawOnDemand(true);
        var lit = probes.Scene(gpu => ProbeScenes.RedWall(gpu, lightIsSpot: false));
        Settle(gpu, lit);
        var point = new Vector3(0.7f, 0.3f, 0f);
        var before = gpu.Renderer.FrameDrawer.ProbeTests.SampleIrradiance([(point, Vector3.UnitX)])[0];
        Assert.True(before.X > 0.01f, $"With the light the probes read {before}.");

        var dark = lit with { Lights = [] };
        int frames = 0;
        do
        {
            Render(gpu, dark, Vector3.Zero);
            frames++;
        }
        while (gpu.Renderer.CatchingUp() && frames < 3 * MaxFrames);

        Assert.InRange(frames, 2, 3 * MaxFrames - 1);
        var after = gpu.Renderer.FrameDrawer.ProbeTests.SampleIrradiance([(point, Vector3.UnitX)])[0];
        Assert.True(after.X >= 0f && after.X < 0.02f * before.X, $"With the light the probes read {before}, at rest without it {after} after {frames} frames.");
        Assert.Equal(0, probes.NewValidationErrors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Moving_the_light_changes_the_probe_and_no_frame_goes_over_budget(bool traced)
    {
        const int MoveFrames = 100;
        const int AfterFrames = 300;
        const int LowFrom = (MoveFrames + AfterFrames) / 2;

        using var probes = Open(traced);
        var gpu = probes.Gpu;
        var scene = probes.Scene(gpu => ProbeScenes.RedWall(gpu, lightIsSpot: false));
        // Settled counts only the two finest cascades, so the coarse ones are still filling in when the light moves; the
        // probes it dirties near the camera go before them.
        Settle(gpu, scene);

        var point = new Vector3(0.7f, 0.3f, 1.5f);
        var before = gpu.Renderer.FrameDrawer.ProbeTests.SampleIrradiance([(point, Vector3.UnitX)])[0];
        var start = scene.Lights[0].Position;

        // The light slides 2 m towards +z, nearer the point, over 100 frames. Half way through the 400 frames the
        // quality drops to Low, which makes the probes' storage again, and from that frame on a frame may update only
        // Low's count. The new storage captures every probe afresh, so the probe is also read just before the drop,
        // where only the light's move can have changed it. An update blends only part of the way to the new light, and
        // the probe has had about one by then, so that check asks for less.
        var budgets = new List<(int Frame, int Updated, int Budget)>();
        var beforeLow = Vector3.Zero;
        for (int frame = 1; frame <= MoveFrames + AfterFrames; frame++)
        {
            if (frame <= MoveFrames)
            {
                scene.Lights[0].Position = start + new Vector3(0f, 0f, 2f * frame / MoveFrames);
            }

            if (frame == LowFrom)
            {
                beforeLow = gpu.Renderer.FrameDrawer.ProbeTests.SampleIrradiance([(point, Vector3.UnitX)])[0];
                gpu.Renderer.Settings.ProbeQuality = ProbeQuality.Low;
            }

            Render(gpu, scene, Vector3.Zero);
            var quality = frame >= LowFrom ? ProbeQuality.Low : ProbeQuality.High;
            budgets.Add((frame, gpu.Renderer.FrameParts.SceneLighting.LightProbes.UpdatesLastFrame, Budget(quality, traced)));
        }

        var after = gpu.Renderer.FrameDrawer.ProbeTests.SampleIrradiance([(point, Vector3.UnitX)])[0];

        Assert.All(budgets, entry => Assert.True(
            entry.Updated <= entry.Budget, $"Frame {entry.Frame} updated {entry.Updated} probes, over its budget of {entry.Budget}."));
        Assert.Contains(budgets, entry => entry.Frame < LowFrom && entry.Updated > Budget(ProbeQuality.Low, traced));
        Assert.True(before.X > 0.01f, $"Before the move the probes read {before}.");
        // This is the check that proves LightChanged works: the drop to Low recaptures every probe, so the last check
        // would pass without it. 1.2x is tuned to about one blend update, as hysteresis keeps a probe from jumping all
        // the way to the moved light's value at once.
        Assert.True(beforeLow.X >= 1.2f * before.X, $"Before the move the probes read {before}, before the drop to Low {beforeLow}.");
        Assert.True(after.X >= 1.5f * before.X, $"Before the move the probes read {before}, after it {after}.");
        Assert.Equal(0, probes.NewValidationErrors);
    }

    [Fact]
    public void A_settled_traced_frame_allocates_no_more_than_one_with_probes_off()
    {
        const int Frames = 60;
        using var probes = Open(traced: true);
        var gpu = probes.Gpu;
        var scene = probes.Scene(gpu => ProbeScenes.RedWall(gpu, lightIsSpot: false));
        Settle(gpu, scene);

        long withProbes = Allocated(RenderEffects.None);
        long without = Allocated(RenderEffects.LightProbes);

        Assert.True(withProbes <= without, $"{Frames} frames allocated {withProbes} bytes with probes, {without} without.");
        Assert.Equal(0, probes.NewValidationErrors);

        long Allocated(RenderEffects off)
        {
            var view = View(scene, Vector3.Zero);
            view.Off = off;
            // Warm up, so lists that grow to the frame's size have grown, and the top-level structure is built.
            for (int frame = 0; frame < 20; frame++)
            {
                gpu.Renderer.Render(view, scene.Draws);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int frame = 0; frame < Frames; frame++)
            {
                gpu.Renderer.Render(view, scene.Draws);
            }

            return GC.GetAllocatedBytesForCurrentThread() - before;
        }
    }

    [Fact]
    public void The_probe_view_draws_a_red_tinted_sphere_beside_the_red_wall()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var scene = ProbeScenes.RedWall(gpu, lightIsSpot: false);
        Settle(gpu, scene);

        // From 3 m back the probe at (0.5, 0.5, 0) has only black sky behind it, so without a sphere the pixel is black.
        // The point 5 cm to its +x is on its sphere, 7.5 cm in radius, where the surface faces the red wall at x = 1.1.
        // No probe is updated, so the sphere shows what settled.
        gpu.Renderer.FrameParts.SceneLighting.LightProbes.UpdatesPaused = true;
        byte[] pixels = Capture(gpu, scene, DebugView.Probes, RenderEffects.AntiAliasing);
        var (r, g, b) = PixelAt(pixels, new Vector3(0.55f, 0.5f, 0f));

        Assert.True(r > 20, $"The sphere's +x side is ({r}, {g}, {b}).");
        Assert.True(r > 2 * g && r > 2 * b, $"The sphere's +x side is ({r}, {g}, {b}).");
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void With_light_probes_off_the_probe_view_draws_no_spheres_and_makes_no_storage()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var scene = ProbeScenes.RedWall(gpu, lightIsSpot: false);

        byte[] pixels = Capture(gpu, scene, DebugView.Probes, RenderEffects.AntiAliasing | RenderEffects.LightProbes);
        var (r, g, b) = PixelAt(pixels, new Vector3(0.55f, 0.5f, 0f));

        Assert.Equal((0, 0, 0), (r, g, b));
        Assert.False(gpu.Renderer.FrameParts.SceneLighting.LightProbes.Volume.Allocated);
        Assert.Equal(0, gpu.ValidationErrors);
    }

    // The probe view's camera: 3 m back from the origin and looking at it.
    private static readonly Vector3 ProbeViewCamera = new(0f, 0f, 3f);

    private static byte[] Capture(GpuFixture gpu, ProbeScene scene, DebugView debugView, RenderEffects off)
    {
        var view = View(scene, ProbeViewCamera);
        view.View = Matrix4x4.CreateLookAt(ProbeViewCamera, Vector3.Zero, Vector3.UnitY);
        view.Picture.DebugView = debugView;
        view.Off = off;
        byte[] pixels = gpu.Renderer.Capture(view, scene.Draws, out int width, out int height);
        Assert.Equal((Size, Size), (width, height));
        return pixels;
    }

    // The colour of the pixel a point lands on, seen from the probe view's camera.
    private static (int R, int G, int B) PixelAt(byte[] pixels, Vector3 point)
    {
        var viewProjection = Matrix4x4.CreateLookAt(ProbeViewCamera, Vector3.Zero, Vector3.UnitY)
            * Projection.PerspectiveInfiniteReversedZ(MathF.PI / 4f, 1f, 0.1f);
        var clip = Vector4.Transform(new Vector4(point, 1f), viewProjection);
        int x = (int)((clip.X / clip.W * 0.5f + 0.5f) * Size);
        // The projection already turns y down, as Vulkan's framebuffer runs.
        int y = (int)((clip.Y / clip.W * 0.5f + 0.5f) * Size);
        int at = (y * Size + x) * 4;
        return (pixels[at], pixels[at + 1], pixels[at + 2]);
    }

    private static int Budget(ProbeQuality quality, bool traced) =>
        traced ? ProbeBudget.For(quality).Traced : ProbeBudget.For(quality).Raster;

    private static float Luminance(Vector3 rgb) => 0.2126f * rgb.X + 0.7152f * rgb.Y + 0.0722f * rgb.Z;

    /// <summary>
    /// A renderer for one path with its probes made anew: the shared one, which traces, or one of its own without ray
    /// queries.
    /// </summary>
    private ProbeRenderer Open(bool traced, bool multiview = true)
    {
        if (!traced)
        {
            return new ProbeRenderer(new GpuFixture(disableRayTracing: true, disableMultiview: !multiview), owned: true);
        }

        Assert.True(shared.Renderer.Gpu.CanTrace, "This test needs a GPU that can trace rays.");
        shared.Renderer.FrameDrawer.ProbeTests.Reset();
        return new ProbeRenderer(shared, owned: false);
    }

    // Renders the scene on a renderer for the path until it settles, and samples it there. Also returns the most probes
    // any one frame updated.
    private (Vector3 Sample, int MostUpdated) Settled(
        bool traced, Func<GpuFixture, ProbeScene> make, Vector3 point, Vector3 normal, bool multiview = true)
    {
        using var probes = Open(traced, multiview);
        var scene = probes.Scene(make);
        int mostUpdated = Settle(probes.Gpu, scene);
        var sample = probes.Gpu.Renderer.FrameDrawer.ProbeTests.SampleIrradiance([(point, normal)])[0];
        Assert.Equal(0, probes.NewValidationErrors);
        return (sample, mostUpdated);
    }

    // The white room, with its probes updated again and again until the light bounced between its walls stops growing,
    // sampled at each point.
    private Vector3[] Converged(bool traced, (Vector3 Point, Vector3 Normal)[] points)
    {
        using var probes = Open(traced);
        var gpu = probes.Gpu;
        var scene = probes.Scene(ProbeScenes.WhiteRoom);
        Settle(gpu, scene);
        Bounce(gpu, scene, traced);
        var samples = gpu.Renderer.FrameDrawer.ProbeTests.SampleIrradiance(points);
        Assert.Equal(0, probes.NewValidationErrors);
        return samples;
    }

    // Updates the white room's probes again and again, until the light bounced between its walls has stopped growing.
    // Each update adds one more bounce, part of the way: in this room about three quarters of the light comes back, so
    // what is left to add shrinks by 1 - alpha / 4 an update. That is 0.875 rasterized, where alpha is 0.5, and 0.9375
    // traced, where it is 0.25, so 35 and 80 rounds each leave under 1%.
    private static void Bounce(GpuFixture gpu, ProbeScene scene, bool traced)
    {
        int rounds = traced ? 80 : 35;
        for (int round = 0; round < rounds; round++)
        {
            gpu.Renderer.FrameDrawer.ProbeTests.MarkDirty(new Vector3(0f, 1.5f, 0f), 2.8f);
            Settle(gpu, scene);
        }
    }

    // Renders until the probes settle, and returns the most probes any one frame updated.
    private static int Settle(GpuFixture gpu, ProbeScene scene)
    {
        int mostUpdated = 0;
        for (int frame = 0; frame < MaxFrames; frame++)
        {
            Render(gpu, scene, Vector3.Zero);
            mostUpdated = Math.Max(mostUpdated, gpu.Renderer.FrameParts.SceneLighting.LightProbes.UpdatesLastFrame);
            if (gpu.Renderer.ProbesSettled)
            {
                return mostUpdated;
            }
        }

        Assert.Fail($"The probes had not settled after {MaxFrames} frames.");
        return mostUpdated;
    }

    // How much a metre of fog of density 0.5 brightens the middle of the picture from the centre of the scene, in 0 to
    // 255, with the effects given off as well as those that add noise or change the exposure from frame to frame. The
    // fog is a box 1.6 metres across that stops 10 cm short of the closed box's walls, so the cells that reach past a
    // wall, lit by the sky outside it, hold none.
    private static float FogLight(GpuFixture gpu, ProbeScene scene, RenderEffects off)
    {
        var view = View(scene, Vector3.Zero);
        view.Off = off | RenderEffects.AntiAliasing | RenderEffects.AutoExposure | RenderEffects.Bloom;
        view.Weather.Fog = new FogSettings();
        float clear = Brightness(Settled(gpu, view, scene));
        view.Extras.FogVolumes = new FogVolumeDraw[]
        {
            new(FogShape.Box, Matrix4x4.CreateScale(1.6f) * Matrix4x4.CreateTranslation(0f, 0f, -0.2f),
                new FogVolumeSettings(0.5f) { EdgeFade = 0f }),
        };
        float fogged = Brightness(Settled(gpu, view, scene));
        return fogged - clear;
    }

    // The picture after the volumetric fog, which keeps 90% of last frame's light, has had 40 frames to settle.
    private static byte[] Settled(GpuFixture gpu, FrameView view, ProbeScene scene)
    {
        for (int frame = 0; frame < 40; frame++)
        {
            gpu.Renderer.Render(view, scene.Draws);
        }

        return gpu.Renderer.Capture(view, scene.Draws, out _, out _);
    }

    // The mean of the middle quarter of a picture, in 0 to 255.
    private static float Brightness(byte[] pixels)
    {
        float sum = 0f;
        int count = 0;
        for (int y = Size * 3 / 8; y < Size * 5 / 8; y++)
        {
            for (int x = Size * 3 / 8; x < Size * 5 / 8; x++)
            {
                int at = (y * Size + x) * 4;
                sum += pixels[at] + pixels[at + 1] + pixels[at + 2];
                count += 3;
            }
        }

        return sum / count;
    }

    private static void Render(GpuFixture gpu, ProbeScene scene, Vector3 camera)
    {
        gpu.Renderer.Render(View(scene, camera), scene.Draws);
    }

    private static FrameView View(ProbeScene scene, Vector3 camera)
    {
        var view = new FrameView
        {
            Width = Size,
            Height = Size,
            View = Matrix4x4.CreateLookAt(camera, camera - Vector3.UnitZ, Vector3.UnitY),
            Projection = Projection.PerspectiveInfiniteReversedZ(MathF.PI / 4f, 1f, 0.1f),
            CameraPosition = camera,
            LocalLights = scene.Lights,
            Lights = scene.Suns ?? [],
            Environment = new EnvironmentSettings { Intensity = scene.SkyIntensity },
            Background = new BackgroundSettings { Radiance = scene.Background },
            Weather = new WeatherSettings { Water = scene.Water },
        };

        // A sun's shadow needs a radius to reach, and without one casts none.
        if (scene.Suns is [{ CastsShadow: true }])
        {
            view.Shadows.Radius = 8f;
        }

        return view;
    }

    // Writes the eight cascade-0 probes round a point, as the lookup finds them for a normal facing up.
    private static void WriteAround(GpuFixture gpu, Vector3 point, Vector3 irradiance)
    {
        var cascades = gpu.Renderer.FrameParts.SceneLighting.LightProbes.Batch.Cascades;
        float spacing = ProbeCascades.Layouts(ProbeQuality.High)[0].Spacing;
        var biased = point + new Vector3(0f, 0.2f * spacing, 0f);
        var cell = new Int3(
            (int)MathF.Floor(biased.X / spacing), (int)MathF.Floor(biased.Y / spacing), (int)MathF.Floor(biased.Z / spacing));
        for (int corner = 0; corner < 8; corner++)
        {
            var at = new Int3(cell.X + (corner & 1), cell.Y + ((corner >> 1) & 1), cell.Z + ((corner >> 2) & 1));
            gpu.Renderer.FrameDrawer.ProbeTests.WriteTile(new ProbeId(0, cascades.Slot(0, at)), irradiance);
        }
    }

    /// <summary>
    /// A renderer lent to one test: its own, disposed after, or the shared one, which gets back its scenes' meshes and
    /// materials, High probes and fresh probe storage, so the tests after it start as they would have.
    /// </summary>
    private sealed class ProbeRenderer(GpuFixture gpu, bool owned) : IDisposable
    {
        private readonly int _errorsAtStart = gpu.ValidationErrors;
        private readonly List<ProbeScene> _scenes = [];

        public GpuFixture Gpu => gpu;

        /// <summary>The validation messages since the renderer was lent.</summary>
        public int NewValidationErrors => gpu.ValidationErrors - _errorsAtStart;

        /// <summary>Makes the scene and gives the renderer its sky, the same radiance all the way round.</summary>
        public ProbeScene Scene(Func<GpuFixture, ProbeScene> make)
        {
            var scene = make(gpu);
            _scenes.Add(scene);
            gpu.Renderer.SetEnvironment(new EnvironmentDescription { Ceiling = scene.Sky, Horizon = scene.Sky, Floor = scene.Sky });
            return scene;
        }

        public void Dispose()
        {
            if (owned)
            {
                gpu.Dispose();
                return;
            }

            var renderer = gpu.Renderer;
            foreach (var mesh in _scenes.SelectMany(scene => scene.Draws).Select(draw => draw.Mesh).Distinct())
            {
                renderer.Assets.DestroyMesh(mesh);
            }

            foreach (var material in _scenes.SelectMany(scene => scene.Draws).Select(draw => draw.Material).Distinct())
            {
                renderer.Assets.DestroyMaterial(material);
            }

            if (_scenes.Count > 0)
            {
                // The environment the renderer starts with, for the tests after this one.
                renderer.SetEnvironment(new EnvironmentDescription
                {
                    Ceiling = new Vector3(0.5f), Horizon = new Vector3(0.4f), Floor = new Vector3(0.2f),
                });
            }

            renderer.Settings.ProbeQuality = ProbeQuality.High;
            renderer.FrameParts.SceneLighting.LightProbes.UpdatesPaused = false;
            renderer.FrameDrawer.ProbeTests.Reset();
        }
    }
}
