using System.Numerics;

namespace Rendition.Gpu.Tests;

/// <summary>Which light probes a frame updates, keeps and forgets as the camera and the lights move, and the view that shows them.</summary>
[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class LiveProbeUpdateTests(GpuFixture shared) : LiveProbeTestBase(shared)
{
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
}
