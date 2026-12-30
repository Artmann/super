using System.Numerics;

namespace Rendition.Gpu.Tests;

/// <summary>A frame with nothing in its scene leaves out what would show nothing, and its picture stays the same.</summary>
[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
[Trait("Speed", "Slow")]
public sealed class EmptySceneGpuTests
{
    [Fact]
    public void The_light_probes_wait_for_something_to_light()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var probes = gpu.Renderer.FrameParts.SceneLighting.LightProbes;

        gpu.RenderOneFrame();
        Assert.False(probes.Volume.Allocated);
        Assert.False(probes.InUse);
        // A screenshot waits for the probes, and would wait for ever.
        Assert.True(gpu.Renderer.ProbesSettled);

        gpu.RenderOneFrame([Cube(gpu)]);
        Assert.True(probes.Volume.Allocated);
        Assert.True(probes.InUse);
        Assert.False(gpu.Renderer.ProbesSettled);

        // Leaving the scene keeps them, so coming back to it doesn't start them again.
        var atlases = probes.Volume.Atlases;
        gpu.RenderOneFrame();
        gpu.RenderOneFrame([Cube(gpu)]);
        Assert.Same(atlases, probes.Volume.Atlases);
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_picture_is_the_same_as_with_something_out_of_sight(bool sky)
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var behind = Cube(gpu) with { Transform = Matrix4x4.CreateTranslation(0f, 0f, 50f) };

        byte[] empty = Picture(gpu, sky, []);
        byte[] full = Picture(gpu, sky, [behind]);

        Assert.NotEqual(0, empty[0] + empty[1] + empty[2]);
        Assert.Equal(full, empty);
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void A_scene_after_an_empty_one_shows_nothing_of_what_was_drawn_before()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var cube = Cube(gpu);
        byte[] before = Picture(gpu, sky: false, [cube]);
        Picture(gpu, sky: false, []);
        var aside = cube with { Transform = Matrix4x4.CreateTranslation(0f, 0f, 50f) };

        byte[] after = gpu.CaptureOneFrame([aside]);

        Assert.NotEqual(gpu.Pixel(before, 0.02f, 0.02f), gpu.Pixel(before, 0.5f, 0.5f));
        Assert.Equal(gpu.Pixel(after, 0.02f, 0.02f), gpu.Pixel(after, 0.5f, 0.5f));
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void The_lighting_built_for_an_empty_frame_lights_the_scene_after_it()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var lighting = gpu.Renderer.FrameParts.FrameTargets.Main.Stages.LightingStage;

        gpu.RenderOneFrame();
        int built = lighting.LightingPasses.Count;
        gpu.RenderOneFrame([Cube(gpu)]);

        Assert.InRange(built, 1, 2);
        Assert.Equal(built, lighting.LightingPasses.Count);
        Assert.Equal(0, gpu.ValidationErrors);
    }

    // The picture after enough frames for the sky's reflections and the smoothing to settle: 48 with the captured one, so
    // each picture ends on the same one of the smoothing's shifts of the camera, which repeat every 8 or 16 frames.
    private static byte[] Picture(GpuFixture gpu, bool sky, DrawItem[] draws)
    {
        var view = gpu.View(DebugView.None);
        view.Background.Radiance = new Vector3(0.15f, 0.16f, 0.18f);
        view.Environment.Intensity = 1f;
        view.Environment.ShowAsBackground = sky;
        // The dither changes from frame to frame.
        view.Off = RenderEffects.Dither;
        for (int i = 0; i < 47; i++)
        {
            gpu.Renderer.Render(view, draws);
        }

        return gpu.Renderer.Capture(view, draws, out _, out _);
    }

    private static DrawItem Cube(GpuFixture gpu)
    {
        var (vertices, indices) = TestMeshes.Cube();
        return gpu.Renderer.Assets.CreateDrawItem(vertices, indices, gpu.Matte);
    }
}
