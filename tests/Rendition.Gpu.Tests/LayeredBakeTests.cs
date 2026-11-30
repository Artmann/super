using System.Numerics;
using Rendition.Vulkan;

namespace Rendition.Gpu.Tests;

// A space bake on a device with no material table, as in the browser: its lightmap pages go in two texture arrays,
// shown to the shaders by name through ResourceTable.Baked. A CountingGpu draws nothing, so these need no GPU.
public sealed class LayeredBakeTests
{
    private const int Side = 4;

    [Fact]
    public void A_space_bakes_pages_become_layers_and_its_rects_name_them()
    {
        var gpu = new CountingGpu();
        using var table = new ResourceTable(gpu, bindless: null);
        var (bake, made, _) = Bake(table, gpu);

        Assert.True(bake.Load("space.lightbake", default));

        // Two irradiance pages in one array; two direction pages then page 0's mask in the other.
        Assert.Equal([2, 3], made.Select(array => array.Layers).ToArray());
        var rects = bake.Rects!;
        Assert.Equal((0, 0, 2), (rects[1].Irradiance, rects[1].Direction, rects[1].Mask));
        Assert.Equal((1, 1, -1), (rects[2].Irradiance, rects[2].Direction, rects[2].Mask));

        var pages = table.Baked!.Pages();
        Assert.Equal(table.TextureArrays.TextureAt(made[0].Handle.Index).WholeView, pages.Single(b => b.Name == "lightmapHalfPages").View);
        Assert.Equal(table.TextureArrays.TextureAt(made[1].Handle.Index).WholeView, pages.Single(b => b.Name == "lightmapBytePages").View);
    }

    [Fact]
    public void Loading_another_bake_lets_the_arrays_go_and_shows_white_until_it_is_read()
    {
        var gpu = new CountingGpu();
        using var table = new ResourceTable(gpu, bindless: null);
        var (bake, made, destroyed) = Bake(table, gpu, mixed: "broken.lightbake");
        Assert.True(bake.Load("space.lightbake", default));

        Assert.False(bake.Load("broken.lightbake", default));

        Assert.Equal(made.Select(array => array.Handle), destroyed);
        var white = table.TextureArrays.TextureAt(table.Defaults.WhiteArray.Index).WholeView;
        Assert.All(table.Baked!.Pages(), bind => Assert.Equal(white, bind.View));
    }

    [Fact]
    public void A_bake_whose_byte_pages_mix_formats_is_refused_with_why()
    {
        var file = File() with { Mask = [Page(LightBakePageFormat.Bc7)] };

        var error = Assert.Throws<InvalidDataException>(() => BakePages.CheckLayers(file));

        Assert.Equal("The bake mixes Rgba8 and Bc7 pages, but here they must be one format.", error.Message);
    }

    [Fact]
    public void A_bake_with_pages_of_two_sizes_is_refused_with_why()
    {
        var file = File() with { Direction = [Page(LightBakePageFormat.Rgba8), Page(LightBakePageFormat.Rgba8, side: 8)] };

        var error = Assert.Throws<InvalidDataException>(() => BakePages.CheckLayers(file));

        Assert.Equal("The bake has a 8x8 page among 4x4 ones, but here every page must be the same size.", error.Message);
    }

    [Fact]
    public void A_default_group_is_made_again_with_the_atlases_a_bake_shows()
    {
        var gpu = new CountingGpu();
        using var table = new ResourceTable(gpu, bindless: null);
        var pipeline = gpu.CreateRenderPipeline(new RenderPipelineDescription { VertexShader = gpu.CreateShader("x.vert"), Targets = [] });
        var before = table.GroupFor(pipeline, 1);
        var irradiance = table.AddTexture(Solid());
        var depth = table.AddTexture(Solid());

        table.Baked!.ShowAtlases(irradiance.Index, depth.Index);
        var after = table.GroupFor(pipeline, 1);

        Assert.NotEqual(before, after);
        Assert.False(gpu.Groups.ContainsKey(before));
        var view = table.Textures.TextureAt(irradiance.Index).WholeView;
        Assert.Contains(gpu.Groups[after], bind => bind.Name == "bakedIrradianceAtlas" && bind.View == view);
        Assert.Equal(after, table.GroupFor(pipeline, 1));
    }

    // A space bake reading from a store that holds File(), and, as mixed, one whose byte pages mix formats. Records
    // each array it makes, with its layer count, and each it lets go.
    private static (SpaceBake Bake, List<(TextureArrayHandle Handle, int Layers)> Made, List<TextureArrayHandle> Destroyed) Bake(
        ResourceTable table, CountingGpu gpu, string? mixed = null)
    {
        List<(TextureArrayHandle, int)> made = [];
        List<TextureArrayHandle> destroyed = [];
        var layered = new SpaceBake.LayeredPages(
            layers =>
            {
                var handle = table.AddTextureArray(new GpuTexture(gpu, layers));
                made.Add((handle, layers.Length));
                return handle;
            },
            destroyed.Add, table.Baked!);
        var files = new Dictionary<string, LightBakeFile> { ["space.lightbake"] = File() };
        if (mixed is not null)
        {
            files[mixed] = File() with { Mask = [Page(LightBakePageFormat.Bc7)] };
        }

        var readable = new ReadableBakes { Inner = new Store(files) };
        return (new SpaceBake(readable, table.AddTexture, _ => { }, layered), made, destroyed);
    }

    // Two pages: draw 1 on page 0, which has a mask, and draw 2 on page 1, which hasn't.
    private static LightBakeFile File() => new(
        default, BakeQuality.Preview,
        [(1UL, new LightmapRect(0, Vector2.One, Vector2.Zero)), (2UL, new LightmapRect(1, Vector2.One, Vector2.Zero))],
        [Page(LightBakePageFormat.Rgba16f), Page(LightBakePageFormat.Rgba16f)],
        [Page(LightBakePageFormat.Rgba8), Page(LightBakePageFormat.Rgba8)],
        [Page(LightBakePageFormat.Rgba8)],
        null, null, null, [], new LightBakeReport([], 0f, 64, TimeSpan.FromSeconds(1)));

    private static LightBakePage Page(LightBakePageFormat format, int side = Side) =>
        new(side, side, format, new byte[TextureData.LevelSize(BakePages.Format(format), side, side)]);

    private static TextureData Solid() => new() { Width = 1, Height = 1, Kind = TextureKind.Linear, Mips = [[255, 255, 255, 255]] };

    private sealed class Store(Dictionary<string, LightBakeFile> files) : IBakeStore
    {
        public bool IsFresh(string file, BakeInputs inputs) => files.ContainsKey(file);

        public LightBakeFile? Load(string file) => files[file];
    }
}
