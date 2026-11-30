using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition.Gpu.Tests;

// Each material's own bind group, as the browser draws without the bindless table, on a CountingGpu that keeps the
// binds of every group it makes.
public sealed class MaterialGroupsTests : IDisposable
{
    private readonly CountingGpu _gpu = new();
    private readonly ResourceTable _table;
    private readonly MaterialGroups _groups;
    private readonly PipelineId _pipeline;

    public MaterialGroupsTests()
    {
        _table = new ResourceTable(_gpu, bindless: null);
        _groups = new MaterialGroups(_gpu, _table);
        _pipeline = _gpu.CreateRenderPipeline(new RenderPipelineDescription { VertexShader = _gpu.CreateShader("x.vert"), Targets = [] });
    }

    public void Dispose()
    {
        _groups.Dispose();
        _table.Dispose();
    }

    [Fact]
    public void Each_material_binds_its_own_base_colour()
    {
        var red = Texture();
        var blue = Texture();
        var first = _table.Materials.Add(new Material { Textures = new MaterialTextures { BaseColor = red } });
        var second = _table.Materials.Add(new Material { Textures = new MaterialTextures { BaseColor = blue } });

        var firstGroup = _groups.For(_pipeline, first);
        var secondGroup = _groups.For(_pipeline, second);

        Assert.NotEqual(firstGroup, secondGroup);
        Assert.Equal(ViewOf(red), Bound(firstGroup, "baseColorTexture"));
        Assert.Equal(ViewOf(blue), Bound(secondGroup, "baseColorTexture"));
    }

    [Fact]
    public void A_material_drawn_again_keeps_its_group()
    {
        var material = _table.Materials.Add(new Material { Textures = new MaterialTextures { BaseColor = Texture() } });

        var group = _groups.For(_pipeline, material);
        Texture();

        Assert.Equal(group, _groups.For(_pipeline, material));
        Assert.Single(_gpu.Groups.Keys, made => made == group);
    }

    [Fact]
    public void A_material_without_textures_binds_the_defaults_the_table_gives_it()
    {
        var material = _table.Materials.Add(new Material());

        var group = _groups.For(_pipeline, material);

        Assert.Equal(ViewOf(_table.Defaults.White), Bound(group, "baseColorTexture"));
        Assert.Equal(ViewOf(_table.Defaults.FlatNormal), Bound(group, "normalTexture"));
        Assert.Equal(ViewOf(_table.Defaults.FlatNormal), Bound(group, "detailNormalTexture"));
        Assert.Equal(ViewOf(_table.Defaults.Grey), Bound(group, "detailColorTexture"));
        Assert.Equal(_table.TextureArrays.TextureAt(_table.Defaults.WhiteArray.Index).WholeView, Bound(group, "shaderArray0"));
    }

    [Fact]
    public void An_updated_material_gets_a_new_group_and_the_old_one_goes()
    {
        var before = Texture();
        var after = Texture();
        var material = _table.Materials.Add(new Material { Textures = new MaterialTextures { BaseColor = before } });
        var old = _groups.For(_pipeline, material);

        _table.Materials.Update(material, new Material { Textures = new MaterialTextures { BaseColor = after } });
        var made = _groups.For(_pipeline, material);

        Assert.NotEqual(old, made);
        Assert.Equal(ViewOf(after), Bound(made, "baseColorTexture"));
        Assert.False(_gpu.Groups.ContainsKey(old));
    }

    [Fact]
    public void A_freed_texture_is_no_longer_bound()
    {
        var texture = Texture();
        var view = ViewOf(texture);
        var material = _table.Materials.Add(new Material { Textures = new MaterialTextures { BaseColor = texture } });
        _groups.For(_pipeline, material);

        _table.Textures.MarkDying(texture.Index);
        _table.Textures.Release(texture.Index);
        var group = _groups.For(_pipeline, material);

        Assert.NotEqual(view, Bound(group, "baseColorTexture"));
        Assert.Equal(ViewOf(_table.Defaults.White), Bound(group, "baseColorTexture"));
    }

    [Fact]
    public void Shader_textures_and_arrays_bind_by_slot()
    {
        var texture = Texture();
        var array = _table.AddTextureArray(new GpuTexture(_gpu, [Solid()]));
        var custom = new CustomSurface();
        custom.Textures[2] = texture;
        custom.Arrays[1] = array;
        var material = _table.Materials.Add(new Material { Custom = custom });

        var group = _groups.For(_pipeline, material);

        Assert.Equal(ViewOf(texture), Bound(group, "shaderTexture2"));
        Assert.Equal(_table.TextureArrays.TextureAt(array.Index).WholeView, Bound(group, "shaderArray1"));
        Assert.Equal(ViewOf(_table.Defaults.White), Bound(group, "shaderTexture0"));
    }

    [Fact]
    public void The_materials_buffer_is_bound_with_them()
    {
        var material = _table.Materials.Add(new Material());

        var group = _groups.For(_pipeline, material);

        Assert.Contains(_gpu.Groups[group], bind => bind.Name == "Materials");
    }

    [Fact]
    public void Checking_a_group_after_another_texture_arrives_allocates_nothing()
    {
        var material = _table.Materials.Add(new Material { Textures = new MaterialTextures { BaseColor = Texture() } });
        var group = _groups.For(_pipeline, material);
        Texture();
        _groups.For(_pipeline, material);
        Texture();

        long before = GC.GetAllocatedBytesForCurrentThread();
        var again = _groups.For(_pipeline, material);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(group, again);
        Assert.Equal(0, allocated);
    }

    [Fact]
    public void Disposing_destroys_the_groups_made()
    {
        var group = _groups.For(_pipeline, _table.Materials.Add(new Material()));

        _groups.Dispose();

        Assert.False(_gpu.Groups.ContainsKey(group));
    }

    private TextureHandle Texture() => _table.AddTexture(new GpuTexture(_gpu, Solid()));

    private ViewId ViewOf(TextureHandle texture) => _table.Textures.TextureAt(texture.Index).WholeView;

    private ViewId Bound(BindGroupId group, string name) => Assert.Single(_gpu.Groups[group], bind => bind.Name == name).View;

    private static TextureData Solid() => new()
    {
        Width = 1,
        Height = 1,
        Kind = TextureKind.Linear,
        Mips = [[255, 255, 255, 255]],
    };
}
