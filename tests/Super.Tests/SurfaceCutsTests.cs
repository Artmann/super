using Rendition;

namespace Super.Tests;

public class SurfaceCutsTests
{
    [Fact]
    public void Every_part_is_kept_with_nothing_switched_off()
    {
        var all = SurfaceParts.CutOuts | SurfaceParts.HeightMaps | SurfaceParts.WearAndDirt | SurfaceParts.Puddles;

        Assert.Equal(all, SurfaceCuts.Kept(RenderEffects.None));
    }

    [Theory]
    [InlineData(RenderEffects.HeightMaps, (uint)(SurfaceParts.CutOuts | SurfaceParts.WearAndDirt | SurfaceParts.Puddles))]
    [InlineData(RenderEffects.WearAndDirt, (uint)(SurfaceParts.CutOuts | SurfaceParts.HeightMaps | SurfaceParts.Puddles))]
    [InlineData(RenderEffects.Puddles, (uint)(SurfaceParts.CutOuts | SurfaceParts.HeightMaps | SurfaceParts.WearAndDirt))]
    public void A_switch_that_is_off_leaves_out_its_own_part_alone(RenderEffects off, uint kept)
    {
        Assert.Equal((SurfaceParts)kept, SurfaceCuts.Kept(off));
    }

    [Fact]
    public void Cut_outs_are_kept_whatever_is_switched_off()
    {
        Assert.Equal(SurfaceParts.CutOuts, SurfaceCuts.Kept(RenderEffects.All));
    }

    [Fact]
    public void The_constants_are_1_for_a_part_kept_and_0_for_one_left_out_by_id()
    {
        Assert.Equal([0u, 1u, 0u, 1u], SurfaceCuts.Constants(SurfaceParts.HeightMaps | SurfaceParts.Puddles));
    }
}
