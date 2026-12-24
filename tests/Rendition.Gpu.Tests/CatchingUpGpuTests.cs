using System.Numerics;

namespace Rendition.Gpu.Tests;

/// <summary>
/// What the renderer tells a window that draws only when something changed: whether it has more to show of a scene that
/// stands still, and for how long the scene goes on changing by the clock.
/// </summary>
[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
[Trait("Speed", "Slow")]
public sealed class CatchingUpGpuTests
{
    // Low's near probes, 4,096 of them, are drawn 8 a frame, so they take 512 frames and some for the ones that move in.
    private const int MostFrames = 1500;

    [Fact]
    public void A_still_scene_is_catching_up_until_its_light_probes_are_drawn()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        gpu.Renderer.Settings.ProbeQuality = ProbeQuality.Low;
        gpu.RenderOneFrame();
        Assert.False(gpu.Renderer.CatchingUp(), "An empty scene has nothing to catch up on.");

        DrawItem[] scene = [Cube(gpu)];
        int frames = 0;
        do
        {
            gpu.RenderOneFrame(scene);
            Assert.True(gpu.Renderer.CatchingUp() != gpu.Renderer.ProbesSettled, $"Frame {frames} has its probes settled and still catches up, or neither.");
            frames++;
        }
        while (gpu.Renderer.CatchingUp() && frames < MostFrames);

        Assert.InRange(frames, 100, MostFrames - 1);
        for (int i = 0; i < 20; i++)
        {
            gpu.RenderOneFrame(scene);
            Assert.False(gpu.Renderer.CatchingUp());
        }

        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void A_reflection_probe_in_line_is_caught_up_on_with_its_picture_and_not_at_all_with_reflections_off()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        const RenderEffects withoutLight = RenderEffects.LightProbes;
        DrawItem[] scene = [Cube(gpu)];
        gpu.RenderOneFrame(scene, off: withoutLight);
        Assert.False(gpu.Renderer.CatchingUp());

        gpu.Renderer.Reflections.Add(new ReflectionProbe { Position = new Vector3(0f, 0f, 2f), BoxMin = new Vector3(-4f), BoxMax = new Vector3(4f) });
        Assert.True(gpu.Renderer.CatchingUp());

        gpu.RenderOneFrame(scene, off: withoutLight | RenderEffects.Reflections);
        Assert.False(gpu.Renderer.CatchingUp(), "With reflections off the probe is never drawn, so nothing would end the wait.");

        gpu.RenderOneFrame(scene, off: withoutLight);
        gpu.RenderOneFrame(scene, off: withoutLight);
        Assert.False(gpu.Renderer.CatchingUp());
        Assert.Equal(1, gpu.Renderer.Reflections.CapturesDrawn);
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void Reflection_probes_photographed_over_and_over_are_caught_up_on_only_until_each_has_a_picture(int count)
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        DrawItem[] scene = [Cube(gpu)];
        var probe = new ReflectionProbe { Position = new Vector3(0f, 0f, 2f), BoxMin = new Vector3(-4f), BoxMax = new Vector3(4f) };
        var handles = Enumerable.Range(0, count).Select(_ => gpu.Renderer.Reflections.Add(probe)).ToArray();

        for (int frame = 0; frame < count + 10; frame++)
        {
            // One is photographed a frame, so the last gets its first picture in the frame of that number.
            Assert.True(gpu.Renderer.CatchingUp() == frame < count, $"Frame {frame} of {count} probes.");
            foreach (var handle in handles)
            {
                gpu.Renderer.Reflections.Update(handle, probe, repeats: true);
            }

            gpu.RenderOneFrame(scene, off: RenderEffects.LightProbes);
        }

        Assert.Equal(count + 10, gpu.Renderer.Reflections.CapturesDrawn);
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Theory]
    [InlineData(true, RenderEffects.None, 4f)] // four stops into the dark, at the default stop a second
    [InlineData(true, RenderEffects.AutoExposure, 0f)]
    [InlineData(false, RenderEffects.None, 0f)]
    public void Only_a_metered_frame_goes_on_changing_by_the_clock(bool asked, RenderEffects off, float seconds)
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var view = gpu.View(DebugView.None);
        view.Off = off;
        view.Picture.Post.AutoExposure = asked;

        gpu.Renderer.Render(view, [Cube(gpu)]);

        Assert.Equal(seconds, gpu.Renderer.SettleSeconds());
    }

    private static DrawItem Cube(GpuFixture gpu)
    {
        var (vertices, indices) = TestMeshes.Cube();
        return gpu.Renderer.Assets.CreateDrawItem(vertices, indices, gpu.Matte);
    }
}
