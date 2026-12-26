using Rendition;

namespace Super.Tests;

public sealed class DebugViewSwitchTests
{
    [Fact]
    public void The_unlit_view_shows_plain_colours_and_leaves_out_what_would_change_them()
    {
        var switches = new FrameSwitches();

        var off = switches.TakeDebugView(View(DebugView.Unlit), canTrace: false, "no VK_KHR_ray_query", "no fillModeNonSolid");

        Assert.Equal(UnlitView.Filled, switches.Unlit);
        Assert.False(switches.TraceView);
        Assert.Equal(
            RenderEffects.AntiAliasing | RenderEffects.Bloom | RenderEffects.DepthOfField | RenderEffects.MotionBlur | RenderEffects.AutoExposure,
            off);
    }

    [Fact]
    public void The_wireframe_view_is_shown_unlit_and_hides_nothing_behind_anything()
    {
        var switches = new FrameSwitches();

        var off = switches.TakeDebugView(View(DebugView.Wireframe), canTrace: false, "no VK_KHR_ray_query");

        Assert.Equal(UnlitView.Lines, switches.Unlit);
        Assert.True(off.HasFlag(RenderEffects.OcclusionCulling));
        Assert.True(off.HasFlag(RenderEffects.DepthFirst));
        Assert.True(off.HasFlag(RenderEffects.Particles));
        Assert.True(off.HasFlag(RenderEffects.AntiAliasing));
    }

    [Fact]
    public void The_wireframe_view_on_a_gpu_that_cannot_draw_lines_says_why_it_cannot()
    {
        var switches = new FrameSwitches();

        var thrown = Assert.Throws<InvalidOperationException>(
            () => switches.TakeDebugView(View(DebugView.Wireframe), canTrace: true, null, "WebGPU can't draw triangles as lines"));

        Assert.Equal(
            "The wireframe debug view needs a GPU that can draw triangles as lines, and this one can't (WebGPU can't draw triangles as lines).",
            thrown.Message);
    }

    [Fact]
    public void The_lit_scene_leaves_nothing_more_out()
    {
        var switches = new FrameSwitches();
        switches.TakeDebugView(View(DebugView.Wireframe), canTrace: true, null);

        var off = switches.TakeDebugView(View(DebugView.None), canTrace: true, null);

        Assert.Equal(UnlitView.Off, switches.Unlit);
        Assert.Equal(RenderEffects.None, off);
    }

    private static FrameView View(DebugView shown) => new()
    {
        Width = 64,
        Height = 64,
        Picture = new PictureSettings { DebugView = shown },
    };
}
