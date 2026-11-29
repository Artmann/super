using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Super.Tests;

public class GpuMaterialTests
{
    [Fact]
    public void Matches_the_std430_layout_of_the_material_struct_in_material_glsl()
    {
        const int vec4 = 16;
        const int scalar = 4;
        int expected =
            vec4                // baseColor
            + 4 * scalar        // metallic, roughness, alphaCutoff, baseColorTexture
            + 4 * scalar        // normalTexture, surfaceTexture, emissiveTexture, clearcoat
            + vec4              // emissive
            + 8 * vec4          // shaderParameters[8]
            + 4 * scalar        // shaderTextures[4]
            + 4 * scalar        // shaderArrays[4]
            + 4 * scalar        // flags, transmission, heightTexture, heightDepth
            + 4 * scalar        // detailColorTexture, detailNormalTexture, detailScale, ior
            + vec4              // subsurface
            + 4 * scalar        // maskTexture, softEdge, wearRoughness, dirtRoughness
            + vec4              // wear
            + vec4              // dirt
            + 4 * scalar        // occlusionTexture, toonSteps, toonRamp, toonPadding
            + vec4;             // toonRim

        Assert.Equal(expected, Unsafe.SizeOf<GpuMaterial>());
    }

    // 64 bytes of fixed values, 128 of shader parameters, 16 and 16 of slots, then the
    // flags, transmission, the height and detail fields and ior, four bytes each, then subsurface.
    // Subsurface is a vec4, so it ends at 272. The mask, the soft edge and the two roughnesses follow at 272, 276, 280
    // and 284, which leaves wear on a 16-byte boundary at 288 and dirt after it at 304, ending at 320. The occlusion
    // texture, the toon steps, the ramp and a padding follow at 320, 324, 328 and 332, so the toon rim lands on a 16-byte
    // boundary at 336, and the struct ends at 352.
    [Theory]
    [InlineData("Surface.BaseColor", 0)]
    [InlineData("Surface.BaseColorTexture", 28)]
    [InlineData("Surface.Clearcoat", 44)]
    [InlineData(nameof(GpuMaterial.Emissive), 48)]
    [InlineData(nameof(GpuMaterial.Flags), 224)]
    [InlineData(nameof(GpuMaterial.Transmission), 228)]
    [InlineData(nameof(GpuMaterial.HeightTexture), 232)]
    [InlineData(nameof(GpuMaterial.HeightDepth), 236)]
    [InlineData(nameof(GpuMaterial.DetailColorTexture), 240)]
    [InlineData(nameof(GpuMaterial.DetailNormalTexture), 244)]
    [InlineData(nameof(GpuMaterial.DetailScale), 248)]
    [InlineData(nameof(GpuMaterial.Ior), 252)]
    [InlineData(nameof(GpuMaterial.Subsurface), 256)]
    [InlineData(nameof(GpuMaterial.MaskTexture), 272)]
    [InlineData(nameof(GpuMaterial.SoftEdge), 276)]
    [InlineData("Layers.WearRoughness", 280)]
    [InlineData("Layers.DirtRoughness", 284)]
    [InlineData("Layers.Wear", 288)]
    [InlineData("Layers.Dirt", 304)]
    [InlineData(nameof(GpuMaterial.OcclusionTexture), 320)]
    [InlineData("Toon.Steps", 324)]
    [InlineData("Toon.Ramp", 328)]
    [InlineData("Toon.Rim", 336)]
    public void Field_sits_where_material_glsl_reads_it(string field, int offset)
    {
        Assert.Equal(offset, OffsetOf(field));
    }

    // The offset of a field, or of a field of a group, such as "Layers.Wear", from the start of the material.
    private static int OffsetOf(string path)
    {
        var type = typeof(GpuMaterial);
        int offset = 0;
        foreach (string name in path.Split('.'))
        {
            offset += (int)Marshal.OffsetOf(type, name);
            type = type.GetField(name)!.FieldType;
        }

        return offset;
    }

    [Fact]
    public void The_scene_vertex_layout_feeds_the_second_uv_set_to_location_6()
    {
        var vertices = Assert.Single(SceneDraws.Vertices);
        var attribute = Assert.Single(vertices.Attributes, a => a.Location == 6);
        Assert.Equal(VertexFormat.Float32x2, attribute.Format);
        // Position 12, normal 12, tangent 16, uv 8, joints 4 and weights 4 come first.
        Assert.Equal(56, attribute.Offset);
        Assert.Equal(64, vertices.Stride);
    }

    [Fact]
    public void Draw_constants_match_the_draw_block_in_material_glsl()
    {
        // vec4 tint, vec4 ghost, int material, int cascade, int firstBone, then the wind's base and sway. Each
        // copy's matrix and swim are in the instance buffer, not here.
        Assert.Equal(0, (int)Marshal.OffsetOf<SceneDraws.DrawConstants>(nameof(SceneDraws.DrawConstants.Tint)));
        Assert.Equal(16, (int)Marshal.OffsetOf<SceneDraws.DrawConstants>(nameof(SceneDraws.DrawConstants.Ghost)));
        Assert.Equal(32, (int)Marshal.OffsetOf<SceneDraws.DrawConstants>(nameof(SceneDraws.DrawConstants.Material)));
        Assert.Equal(36, (int)Marshal.OffsetOf<SceneDraws.DrawConstants>(nameof(SceneDraws.DrawConstants.Cascade)));
        Assert.Equal(40, (int)Marshal.OffsetOf<SceneDraws.DrawConstants>(nameof(SceneDraws.DrawConstants.FirstBone)));
        Assert.Equal(44, (int)Marshal.OffsetOf<SceneDraws.DrawConstants>(nameof(SceneDraws.DrawConstants.WindBase)));
        Assert.Equal(48, (int)Marshal.OffsetOf<SceneDraws.DrawConstants>(nameof(SceneDraws.DrawConstants.WindSway)));
        // 52 bytes of fields, rounded up so the vec4 the probe capture adds after them starts at 64, where a vec4 must.
        Assert.Equal(64, Unsafe.SizeOf<SceneDraws.DrawConstants>());
    }

    [Fact]
    public void A_copys_instance_matches_the_instance_struct_in_instances_glsl()
    {
        // mat4 model, then vec4 swim.
        Assert.Equal(0, (int)Marshal.OffsetOf<GpuInstance>(nameof(GpuInstance.Model)));
        Assert.Equal(64, (int)Marshal.OffsetOf<GpuInstance>(nameof(GpuInstance.Swim)));
        Assert.Equal(80, Unsafe.SizeOf<GpuInstance>());
    }
}
