using Rendition;
using Rendition.Passes;

namespace Super.Tests;

public sealed class TargetUseTests
{
    private const RenderEffects Readers = RenderEffects.AntiAliasing | RenderEffects.Reflections | RenderEffects.ScreenBounce;

    // What the screen bounce, the reflections and anti-aliasing don't decide.
    private const TargetUses Others = TargetUses.Occlusion | TargetUses.Bloom | TargetUses.LensFlare | TargetUses.Decals;

    [Fact]
    public void Everything_on_uses_every_target() => Assert.Equal(TargetUses.All, TargetUse.Of(RenderEffects.None));

    [Fact]
    public void Without_anti_aliasing_reflections_and_bounce_the_pictures_are_not_used() =>
        Assert.Equal(Others, TargetUse.Of(Readers));

    [Fact]
    public void Anti_aliasing_reads_its_picture_and_the_last_one() =>
        Assert.Equal(Others | TargetUses.AntiAliased | TargetUses.History, TargetUse.Of(Readers & ~RenderEffects.AntiAliasing));

    [Fact]
    public void Reflections_read_the_last_picture() =>
        Assert.Equal(Others | TargetUses.Reflections | TargetUses.History, TargetUse.Of(Readers & ~RenderEffects.Reflections));

    [Fact]
    public void The_bounce_reads_the_last_picture_only_with_the_occlusion_it_rides()
    {
        var off = Readers & ~RenderEffects.ScreenBounce;
        Assert.Equal(Others | TargetUses.History, TargetUse.Of(off));
        Assert.Equal(Others & ~TargetUses.Occlusion, TargetUse.Of(off | RenderEffects.AmbientOcclusion));
    }

    [Theory]
    [InlineData(RenderEffects.AmbientOcclusion, (int)TargetUses.Occlusion)]
    [InlineData(RenderEffects.Bloom, (int)TargetUses.Bloom)]
    [InlineData(RenderEffects.LensFlare, (int)TargetUses.LensFlare)]
    [InlineData(RenderEffects.Decals, (int)TargetUses.Decals)]
    public void An_effect_that_is_off_uses_no_target_of_its_own(RenderEffects off, int unused) =>
        Assert.Equal(TargetUses.All & ~(TargetUses)unused, TargetUse.Of(off));

    [Theory]
    [InlineData(RenderEffects.Bloom, true)]
    [InlineData(RenderEffects.Bloom | RenderEffects.ScreenEffects, false)]
    public void The_soft_blur_reads_blooms_chain_only_when_it_is_drawn(RenderEffects off, bool made)
    {
        var view = new FrameView { Picture = new PictureSettings { Post = new PostSettings { Screen = new ScreenEffects { Blur = 1f } } } };
        var uses = new TargetUseHistory();

        uses.Take(view, TargetUses.None, off, RenderEffects.None);

        Assert.Equal(made, uses.Value.HasFlag(TargetUses.Bloom));
    }

    [Fact]
    public void An_empty_scene_keeps_what_was_made_for_what_it_leaves_out() =>
        Assert.Equal(TargetUses.All, TargetUse.Keeping(TargetUses.All, RenderEffects.AmbientOcclusion, RenderEffects.AmbientOcclusion));

    [Fact]
    public void An_empty_scene_makes_nothing_for_what_it_leaves_out() =>
        Assert.Equal(
            TargetUses.All & ~TargetUses.Occlusion,
            TargetUse.Keeping(TargetUses.None, RenderEffects.AmbientOcclusion, RenderEffects.AmbientOcclusion));

    [Fact]
    public void An_effect_switched_off_in_an_empty_scene_is_not_kept() =>
        Assert.Equal(
            TargetUses.All & ~TargetUses.Bloom,
            TargetUse.Keeping(TargetUses.All, RenderEffects.Bloom | RenderEffects.AmbientOcclusion, RenderEffects.AmbientOcclusion));
}
