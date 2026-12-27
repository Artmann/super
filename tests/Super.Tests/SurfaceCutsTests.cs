using Rendition;

namespace Super.Tests;

public class SurfaceCutsTests
{
    [Fact]
    public void Every_part_is_kept_with_nothing_switched_off()
    {
        var all = SurfaceParts.CutOuts | SurfaceParts.HeightMaps | SurfaceParts.WearAndDirt | SurfaceParts.Puddles | SurfaceParts.BakedLight;

        Assert.Equal(all, SurfaceCuts.Kept(RenderEffects.None, namesBakes: true));
    }

    [Theory]
    [InlineData(RenderEffects.HeightMaps, (uint)SurfaceParts.HeightMaps)]
    [InlineData(RenderEffects.WearAndDirt, (uint)SurfaceParts.WearAndDirt)]
    [InlineData(RenderEffects.Puddles, (uint)SurfaceParts.Puddles)]
    [InlineData(RenderEffects.BakedLighting, (uint)SurfaceParts.BakedLight)]
    public void A_switch_that_is_off_leaves_out_its_own_part_alone(RenderEffects off, uint cut)
    {
        Assert.Equal(SurfaceParts.All & ~(SurfaceParts)cut, SurfaceCuts.Kept(off, namesBakes: true));
    }

    [Fact]
    public void A_frame_that_names_no_baked_area_leaves_out_the_baked_light_alone()
    {
        Assert.Equal(SurfaceParts.All & ~SurfaceParts.BakedLight, SurfaceCuts.Kept(RenderEffects.None, namesBakes: false));
    }

    [Fact]
    public void Cut_outs_are_kept_whatever_is_switched_off()
    {
        Assert.Equal(SurfaceParts.CutOuts, SurfaceCuts.Kept(RenderEffects.All, namesBakes: false));
    }

    [Fact]
    public void The_constants_are_1_for_a_part_kept_and_0_for_one_left_out_by_id()
    {
        Assert.Equal([0u, 1u, 0u, 1u, 0u], SurfaceCuts.Constants(SurfaceParts.HeightMaps | SurfaceParts.Puddles));
    }
}
