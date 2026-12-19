using Rendition;
using Rendition.Passes;

namespace Super.Tests;

public sealed class TargetUseTests
{
    private const RenderEffects Readers = RenderEffects.AntiAliasing | RenderEffects.Reflections | RenderEffects.ScreenBounce;

    [Fact]
    public void Everything_on_uses_every_target() => Assert.Equal(TargetUses.All, TargetUse.Of(RenderEffects.None));

    [Fact]
    public void Without_anti_aliasing_reflections_and_bounce_no_target_is_used() =>
        Assert.Equal(TargetUses.None, TargetUse.Of(Readers));

    [Fact]
    public void Anti_aliasing_reads_its_picture_and_the_last_one() =>
        Assert.Equal(TargetUses.AntiAliased | TargetUses.History, TargetUse.Of(Readers & ~RenderEffects.AntiAliasing));

    [Fact]
    public void Reflections_read_the_last_picture() =>
        Assert.Equal(TargetUses.Reflections | TargetUses.History, TargetUse.Of(Readers & ~RenderEffects.Reflections));

    [Fact]
    public void The_bounce_reads_the_last_picture_only_with_the_occlusion_it_rides()
    {
        var off = Readers & ~RenderEffects.ScreenBounce;
        Assert.Equal(TargetUses.History, TargetUse.Of(off));
        Assert.Equal(TargetUses.None, TargetUse.Of(off | RenderEffects.AmbientOcclusion));
    }
}
