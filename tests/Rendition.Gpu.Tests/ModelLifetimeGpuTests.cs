using System.Numerics;

namespace Rendition.Gpu.Tests;

/// <summary>
/// What <see cref="RendererAssets.CreateModel"/> makes, <see cref="RendererAssets.DestroyModel"/> must free. A cooked
/// model can carry a material that no part draws with, such as a default one Assimp adds, and loading and unloading
/// such a model used to leak that material and its textures until the 1024 material slots ran out.
/// </summary>
[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class ModelLifetimeGpuTests(GpuFixture gpu)
{
    [Fact]
    public void Destroying_a_model_frees_a_textured_material_that_no_part_uses()
    {
        int errors = gpu.ValidationErrors;
        var model = ModelWithASpareMaterial();
        var before = LiveSlots();

        for (int i = 0; i < 3; i++)
        {
            var parts = gpu.Renderer.Assets.CreateModel(model);
            gpu.RenderOneFrame(parts);
            gpu.Renderer.Assets.DestroyModel(parts);
            for (int frame = 0; frame < 3; frame++)
            {
                gpu.RenderOneFrame([]);
            }
        }

        var after = LiveSlots();
        Assert.True(before.Materials == after.Materials,
            $"{after.Materials - before.Materials} material slots are still held after the model was destroyed three times.");
        Assert.True(before.Textures == after.Textures,
            $"{after.Textures - before.Textures} texture slots are still held after the model was destroyed three times.");
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_models_spare_material_keeps_its_index_for_the_finish_callback()
    {
        int errors = gpu.ValidationErrors;
        var model = ModelWithASpareMaterial(spareFirst: true);
        var seen = new List<int>();

        var parts = gpu.Renderer.Assets.CreateModel(model, (index, material) =>
        {
            seen.Add(index);
            return material;
        });
        try
        {
            // Only the used material is made, and it's still known by its index in the model.
            Assert.Equal([1], seen);
            Assert.Single(parts);
            gpu.RenderOneFrame(parts);
        }
        finally
        {
            gpu.Renderer.Assets.DestroyModel(parts);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    private (int Materials, int Textures) LiveSlots()
    {
        var resources = gpu.Renderer.FrameParts.SceneStores.Resources;
        int materials = 0;
        for (int i = 0; i < Rendition.Vulkan.MaterialTable.MaxMaterials; i++)
        {
            if (resources.Materials.IsLive(new MaterialHandle(i)))
            {
                materials++;
            }
        }

        int textures = 0;
        for (int i = 0; i < resources.Textures.Capacity; i++)
        {
            if (resources.Textures.IsLive(i) || resources.Textures.IsDying(i))
            {
                textures++;
            }
        }

        return (materials, textures);
    }

    /// <summary>
    /// A quad drawn with one plain material, next to a spare material that no part uses and that reads the model's
    /// only texture.
    /// </summary>
    private static ModelData ModelWithASpareMaterial(bool spareFirst = false)
    {
        var (vertices, indices) = TestMeshes.Quad();
        var plain = Material(new Vector4(0.6f, 0.6f, 0.6f, 1f), texture: -1);
        var spare = Material(Vector4.One, texture: 0);
        byte[] rgba = new byte[4 * 4 * 4];
        Array.Fill(rgba, (byte)200);
        return new ModelData
        {
            Vertices = vertices,
            Indices = indices,
            Parts = [new ModelPart { IndexCount = (uint)indices.Length, Material = spareFirst ? 1 : 0 }],
            Materials = spareFirst ? [spare, plain] : [plain, spare],
            Textures = [TextureData.FromPixels(4, 4, TextureKind.Color, rgba)],
        };
    }

    private static ModelMaterial Material(Vector4 color, int texture) => new()
    {
        BaseColor = color,
        Roughness = 0.8f,
        BaseColorTexture = texture,
        NormalTexture = -1,
        SurfaceTexture = -1,
        EmissiveTexture = -1,
        HeightTexture = -1,
        DetailColorTexture = -1,
        DetailNormalTexture = -1,
    };
}
