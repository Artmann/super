using Rendition;
using Rendition.Vulkan;

namespace Super.Tests;

public class LightingCutsTests
{
    [Fact]
    public void Every_part_is_kept_with_nothing_switched_off_and_every_look_in_use()
    {
        var looks = MaterialLooks.Subsurface | MaterialLooks.Toon | MaterialLooks.Outline;

        Assert.Equal(LightingParts.All, LightingCuts.Kept(RenderEffects.None, looks));
    }

    [Fact]
    public void Subsurface_toon_and_outlines_are_left_out_while_no_live_material_has_them()
    {
        var kept = LightingCuts.Kept(RenderEffects.None, MaterialLooks.None);

        Assert.Equal(LightingParts.All & ~(LightingParts.Subsurface | LightingParts.Toon | LightingParts.Outlines), kept);
    }

    [Fact]
    public void Subsurface_is_left_out_while_its_switch_is_off_even_with_a_material_that_has_it()
    {
        var kept = LightingCuts.Kept(RenderEffects.Subsurface, MaterialLooks.Subsurface);

        Assert.False(kept.HasFlag(LightingParts.Subsurface));
    }

    [Theory]
    [InlineData(RenderEffects.SunShadows, (uint)LightingParts.SunShadows)]
    [InlineData(RenderEffects.ContactShadows, (uint)LightingParts.ContactShadows)]
    [InlineData(RenderEffects.LocalLights, (uint)LightingParts.LocalLights)]
    [InlineData(RenderEffects.LightShadows, (uint)LightingParts.LightShadows)]
    [InlineData(RenderEffects.AmbientOcclusion, (uint)LightingParts.AmbientOcclusion)]
    [InlineData(RenderEffects.Specular, (uint)LightingParts.Specular)]
    [InlineData(RenderEffects.MultiscatterSpecular, (uint)LightingParts.MultiscatterSpecular)]
    [InlineData(RenderEffects.Reflections, (uint)LightingParts.ScreenReflections)]
    [InlineData(RenderEffects.PlanarReflections, (uint)LightingParts.PlanarReflections)]
    [InlineData(RenderEffects.Haze, (uint)LightingParts.Haze)]
    [InlineData(RenderEffects.AerialPerspective, (uint)LightingParts.Air)]
    [InlineData(RenderEffects.Clouds, (uint)LightingParts.Clouds)]
    [InlineData(RenderEffects.Underwater, (uint)LightingParts.Underwater)]
    public void A_switch_that_is_off_leaves_out_its_own_part_alone(RenderEffects off, uint part)
    {
        var looks = MaterialLooks.Subsurface | MaterialLooks.Toon | MaterialLooks.Outline;

        Assert.Equal(LightingParts.All & ~(LightingParts)part, LightingCuts.Kept(off, looks));
    }

    [Theory]
    [InlineData(RenderEffects.Fog, true)]
    [InlineData(RenderEffects.VolumetricFog, true)]
    [InlineData(RenderEffects.Fog | RenderEffects.VolumetricFog, false)]
    public void The_fog_is_left_out_only_when_the_height_fog_and_the_volumetric_fog_are_both_off(RenderEffects off, bool kept)
    {
        Assert.Equal(kept, LightingCuts.Kept(off, MaterialLooks.None).HasFlag(LightingParts.Fog));
    }

    [Theory]
    [InlineData(RenderEffects.LocalLights, (uint)LightingParts.LocalLights)]
    [InlineData(RenderEffects.Specular, (uint)LightingParts.Specular)]
    [InlineData(RenderEffects.MultiscatterSpecular, (uint)LightingParts.MultiscatterSpecular)]
    [InlineData(RenderEffects.Fog | RenderEffects.VolumetricFog, (uint)LightingParts.Fog)]
    [InlineData(RenderEffects.AerialPerspective, (uint)LightingParts.Air)]
    public void Glass_leaves_out_a_part_it_has_when_its_switch_is_off(RenderEffects off, uint part)
    {
        Assert.Equal(LightingParts.All & ~(LightingParts)part, LightingCuts.ForGlass(off));
    }

    [Theory]
    [InlineData(RenderEffects.LocalLights, (uint)LightingParts.LocalLights)]
    [InlineData(RenderEffects.Underwater, (uint)LightingParts.Underwater)]
    [InlineData(RenderEffects.Fog | RenderEffects.VolumetricFog, (uint)LightingParts.Fog)]
    [InlineData(RenderEffects.Haze, (uint)LightingParts.Haze)]
    [InlineData(RenderEffects.AerialPerspective, (uint)LightingParts.Air)]
    public void Particles_leave_out_a_part_they_have_when_its_switch_is_off(RenderEffects off, uint part)
    {
        Assert.Equal(LightingParts.All & ~(LightingParts)part, LightingCuts.ForParticles(off));
    }

    [Fact]
    public void Glass_and_particles_keep_every_part_they_do_not_have_whatever_is_switched_off()
    {
        var off = RenderEffects.SunShadows | RenderEffects.SoftShadows | RenderEffects.Subsurface | RenderEffects.Clouds | RenderEffects.Reflections;

        Assert.Equal(LightingParts.All, LightingCuts.ForGlass(off | RenderEffects.Haze | RenderEffects.Underwater));
        Assert.Equal(LightingParts.All, LightingCuts.ForParticles(off | RenderEffects.Specular | RenderEffects.MultiscatterSpecular));
    }

    [Fact]
    public void The_constants_are_1_for_a_part_kept_and_0_for_one_left_out_by_id()
    {
        uint[] constants = LightingCuts.Constants(LightingParts.SunShadows | LightingParts.LightShadows | LightingParts.Underwater);

        Assert.Equal(19, constants.Length);
        Assert.Equal([1u, 0u, 0u, 1u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 1u, 0u, 0u], constants);
    }
}
