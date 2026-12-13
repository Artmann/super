using Rendition;

namespace Super.Tests;

public class OcclusionCutsTests
{
    [Fact]
    public void Every_part_is_kept_with_nothing_switched_off()
    {
        Assert.Equal(OcclusionParts.Bounce | OcclusionParts.Overhead, OcclusionCuts.Kept(RenderEffects.None));
    }

    [Fact]
    public void The_bounce_is_left_out_with_the_screen_bounce_off()
    {
        Assert.Equal(OcclusionParts.Overhead, OcclusionCuts.Kept(RenderEffects.ScreenBounce));
    }

    [Fact]
    public void The_shade_overhead_is_left_out_with_the_sun_shadows_off()
    {
        Assert.Equal(OcclusionParts.Bounce, OcclusionCuts.Kept(RenderEffects.SunShadows));
    }

    [Fact]
    public void The_constants_are_1_for_a_part_kept_and_0_for_one_left_out_by_id()
    {
        Assert.Equal([0u, 1u], OcclusionCuts.Constants(OcclusionParts.Overhead));
    }
}
