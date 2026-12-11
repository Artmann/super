using System.Text.RegularExpressions;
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

    [Fact]
    public void The_constants_are_1_for_a_part_kept_and_0_for_one_left_out_by_id()
    {
        uint[] constants = LightingCuts.Constants(LightingParts.SunShadows | LightingParts.LightShadows | LightingParts.Underwater);

        Assert.Equal(18, constants.Length);
        Assert.Equal([1u, 0u, 0u, 1u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 0u, 1u, 0u], constants);
    }

    // The shader's constant ids follow the bits of LightingParts: constant_id i is the part at bit i, named the same in
    // upper snake case.
    [Fact]
    public void The_shaders_constant_ids_match_the_parts_bits()
    {
        var source = Shader("lighting_cuts.glsl");
        var declared = Regex.Matches(source, @"layout\(constant_id = (\d+)\) const bool (\w+) = true;")
            .ToDictionary(m => int.Parse(m.Groups[1].Value), m => m.Groups[2].Value);

        Assert.Equal(LightingCuts.Count, declared.Count);
        for (int i = 0; i < LightingCuts.Count; i++)
        {
            var part = (LightingParts)(1u << i);
            Assert.True(declared.TryGetValue(i, out string? name), $"lighting_cuts.glsl has no constant_id {i}.");
            Assert.Equal(SnakeCase(part.ToString()), name);
        }
    }

    // !CONSTANT becomes an OpSpecConstantOp, which naga can't turn into WGSL, so the web build would fail.
    [Theory]
    [InlineData("lighting.frag")]
    [InlineData("sun_shadows.glsl")]
    [InlineData("lighting_reflections.glsl")]
    [InlineData("screen_occlusion.glsl")]
    [InlineData("toon.glsl")]
    public void No_lighting_part_is_negated_on_its_own(string file)
    {
        var names = Regex.Matches(Shader("lighting_cuts.glsl"), @"const bool (\w+) = true;").Select(m => m.Groups[1].Value).ToArray();
        Assert.Equal(LightingCuts.Count, names.Length);

        var negated = Regex.Matches(Shader(file), $@"!\s*\(?\s*({string.Join("|", names)})\b").Select(m => m.Value).ToArray();

        Assert.Empty(negated);
    }

    private static string SnakeCase(string name) => Regex.Replace(name, "(?<=[a-z])([A-Z])", "_$1").ToUpperInvariant();

    private static string Shader(string name)
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            string path = Path.Combine(folder.FullName, "src", "Rendition", "Shaders", name);
            if (File.Exists(path))
            {
                return File.ReadAllText(path);
            }
        }

        throw new FileNotFoundException($"No {name} above {AppContext.BaseDirectory}.");
    }
}
