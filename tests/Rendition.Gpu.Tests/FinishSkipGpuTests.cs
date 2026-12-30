using System.Numerics;

namespace Rendition.Gpu.Tests;

// A frame whose finish pass would only copy the tonemapped picture has the tonemap write the window itself. A fade that
// has not started draws the same colours through the finish pass, so the two must match to the last step.
[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class FinishSkipGpuTests(GpuFixture gpu)
{
    private const int Size = 128;

    private static readonly ScreenTransition Waiting = new() { Style = TransitionStyle.Fade, Amount = 0f };

    [Fact]
    public void A_picture_the_tonemap_writes_to_the_window_is_the_one_the_finish_pass_would_copy()
    {
        int errors = gpu.ValidationErrors;

        var copied = Capture(new PictureSettings { Transition = Waiting }, RenderEffects.All);
        Assert.False(Skipped);
        var straight = Capture(default, RenderEffects.All);
        Assert.True(Skipped);

        Assert.True(copied.Distinct().Count() > 20, "The sky should have many shades for this test to see anything.");
        Assert.Equal(copied, straight);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_debug_view_the_tonemap_writes_to_the_window_is_the_one_the_finish_pass_would_copy()
    {
        int errors = gpu.ValidationErrors;
        var assets = gpu.Renderer.Assets;
        var (vertices, indices) = TestMeshes.Quad();
        var quad = assets.CreateDrawItem(vertices, indices, gpu.Matte) with { Transform = Matrix4x4.CreateTranslation(0f, 0f, -2f) };
        const RenderEffects off = RenderEffects.All & ~RenderEffects.Materials;

        var copied = Capture(new PictureSettings { Transition = Waiting, DebugView = DebugView.Unlit }, off, quad);
        var straight = Capture(new PictureSettings { DebugView = DebugView.Unlit }, off, quad);
        assets.DestroyMesh(quad.Mesh);

        Assert.True(Skipped);
        Assert.Contains(copied, value => value is > 50 and < 250);
        Assert.Equal(copied, straight);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void The_dither_keeps_the_finish_pass()
    {
        Capture(default, RenderEffects.All & ~RenderEffects.Dither);

        Assert.False(Skipped);
    }

    private bool Skipped => gpu.Renderer.FrameParts.FrameStages.FinishStage.PassSkipped;

    private byte[] Capture(in PictureSettings picture, RenderEffects off, params DrawItem[] draws) =>
        TestSky.Capture(gpu, TestSky.Bare(Size) with { Picture = picture, Off = off }, draws, 2, out _);
}
