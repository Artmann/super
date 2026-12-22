namespace Rendition.Gpu.Tests;

// Pipelines are still being built on other threads when a renderer has just been made, so what closes it, shares its
// device or swaps its shaders has to wait for them.
[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class PipelineBuildGpuTests
{
    [Fact]
    public void A_renderer_closed_as_soon_as_it_is_made_leaves_nothing_behind()
    {
        for (int i = 0; i < 3; i++)
        {
            var gpu = new GpuFixture(disableRayTracing: false);
            var validation = gpu.Context.Validation!;
            gpu.Dispose();

            Assert.Equal(0, validation.Errors);
        }
    }

    // The outer renderer's own device, so closing it finds what the inner one left on it.
    [Fact]
    public void An_inner_renderer_closed_as_soon_as_it_is_made_leaves_nothing_on_the_outer_one_s_device()
    {
        var gpu = new GpuFixture(disableRayTracing: false);
        var validation = gpu.Context.Validation!;
        gpu.RenderOneFrame();

        for (int i = 0; i < 5; i++)
        {
            var inner = InnerRenderers.Create(gpu.Renderer, new InnerRendererOptions(64, 64), out var picture);
            inner.Dispose();
            gpu.Renderer.Assets.DestroyTexture(picture);
        }

        gpu.RenderOneFrame();
        gpu.Dispose();

        Assert.Equal(0, validation.Errors);
    }

    // Most of a renderer's pipelines draw with fullscreen.vert, so some are waiting, some running and some done.
    [Fact]
    public void Shaders_swapped_before_the_first_frame_draw_it_and_leave_no_pipeline_behind()
    {
        var gpu = new GpuFixture(disableRayTracing: false, liveShaders: true);
        var validation = gpu.Context.Validation!;

        int built = gpu.Renderer.Assets.ReloadShaders(new HashSet<string> { "fullscreen.vert" });
        gpu.RenderOneFrame();
        gpu.Dispose();

        Assert.True(built > 10, $"Only {built} pipelines were built again.");
        Assert.Equal(0, validation.Errors);
    }
}
