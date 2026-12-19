using System.Numerics;

namespace Rendition.Gpu.Tests;

// What a material was made with can be read back, so another can be made like it, and its writes tell a copy when the
// material changed under it.
[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class MaterialReadBackGpuTests
{
    [Fact]
    public void A_material_reads_back_as_it_was_made_and_as_it_was_changed()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var assets = gpu.Renderer.Assets;
        var texture = assets.CreateTexture(TextureData.FromPixels(1, 1, TextureKind.Color, [255, 128, 0, 255]));
        var made = new Material { BaseColor = new Vector4(0.5f, 0.25f, 1f, 1f), Roughness = 0.3f, Textures = new MaterialTextures { BaseColor = texture } };
        var handle = assets.CreateMaterial(made);

        var first = gpu.Renderer.MaterialOf(handle);
        assets.UpdateMaterial(handle, made with { Roughness = 0.9f });

        Assert.Equal(new Vector4(0.5f, 0.25f, 1f, 1f), first.BaseColor);
        Assert.Equal(0.3f, first.Roughness);
        Assert.Equal(texture, first.Textures.BaseColor);
        Assert.Equal(0.9f, gpu.Renderer.MaterialOf(handle).Roughness);
    }

    [Fact]
    public void Changing_a_material_counts_as_a_write()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var assets = gpu.Renderer.Assets;
        var handle = assets.CreateMaterial(new Material { Roughness = 0.3f });
        int made = gpu.Renderer.WritesOf(handle);

        assets.UpdateMaterial(handle, new Material { Roughness = 0.9f });

        Assert.Equal(made + 1, gpu.Renderer.WritesOf(handle));
    }

    [Fact]
    public void A_destroyed_material_cant_be_read_back()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var assets = gpu.Renderer.Assets;
        var handle = assets.CreateMaterial(new Material { Roughness = 0.3f });
        assets.DestroyMaterial(handle);

        var error = Assert.Throws<ArgumentException>(() => gpu.Renderer.MaterialOf(handle));

        Assert.StartsWith("The material does not exist.", error.Message);
    }
}
