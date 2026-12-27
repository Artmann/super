using System.Numerics;
using System.Security.Cryptography;
using Rendition;
using Super.Testing;

namespace Super.Tests;

public class ContentTests
{
    private static readonly Vertex[] Triangle =
    [
        new(new Vector3(0f, 0f, 0f), Vector3.UnitY, new Vector4(1f, 0f, 0f, 1f), Vector2.Zero),
        new(new Vector3(1f, 0f, 0f), Vector3.UnitY, new Vector4(1f, 0f, 0f, 1f), Vector2.UnitX),
        new(new Vector3(0f, 0f, 1f), Vector3.UnitY, new Vector4(1f, 0f, 0f, 1f), Vector2.UnitY),
    ];

    private static readonly uint[] Indices = [0, 1, 2];

    private static GeneratedMesh Mesh(Surface surface) => new(Triangle, Indices, surface);

    [Fact]
    public void Mesh_with_unnamed_texture_throws_naming_the_field()
    {
        var content = new Content(new MemoryContent());

        var problem = Assert.Throws<ArgumentException>(() =>
            content.Mesh(Mesh(new Surface { ColorTexture = new TextureRef(7) })));

        Assert.Contains("ColorTexture", problem.Message);
    }

    [Fact]
    public void Mesh_with_a_shader_texture_that_is_really_a_shader_throws_with_the_index()
    {
        var content = new Content(new MemoryContent());
        var shader = content.Shader("terrain");

        var problem = Assert.Throws<ArgumentException>(() =>
            content.Mesh(Mesh(new Surface { Shader = new SurfaceShader(shader) { Textures = [new TextureRef(shader.Index)] } })));

        Assert.Contains("Shader.Textures[0]", problem.Message);
    }

    [Fact]
    public void Texture_array_with_an_unnamed_layer_throws_with_the_index()
    {
        var content = new Content(new MemoryContent());
        var first = content.Texture(new GeneratedTexture(1, [255, 255, 255, 255]));

        var problem = Assert.Throws<ArgumentException>(() => content.TextureArray(first, new TextureRef(9)));

        Assert.Contains("layers[1]", problem.Message);
    }

    [Fact]
    public void Texture_array_of_images_made_in_code_names_the_array_alone()
    {
        var content = new Content(new MemoryContent());
        GeneratedTexture[] layers = [new(1, [10, 20, 30, 255]), new(1, [40, 50, 60, 255])];

        var array = content.TextureArray(layers, TextureKind.Linear);

        var item = Assert.IsType<TextureArrayItem>(Assert.Single(content.Store.Items));
        Assert.Equal(1, array.Index);
        Assert.Equal(layers, item.Layers.Select(layer => layer.Generated));
        Assert.All(item.Layers, layer => Assert.Equal(TextureKind.Linear, layer.Kind));
    }

    [Fact]
    public void Texture_array_of_images_made_in_code_is_read_as_one_of_textures_is()
    {
        var content = new Content(new MemoryContent());
        GeneratedTexture[] layers = [new(1, [10, 20, 30, 255]), new(1, [40, 50, 60, 255])];
        var named = content.TextureArray(content.Texture(layers[0]), content.Texture(layers[1]));

        var alone = content.TextureArray(layers);

        var expected = (TextureData[])ItemReads.Prepare(content.Store.Items[named.Index - 1], content.Store.Files);
        var read = (TextureData[])ItemReads.Prepare(content.Store.Items[alone.Index - 1], content.Store.Files);
        Assert.Equal(2, read.Length);
        for (int i = 0; i < read.Length; i++)
        {
            Assert.Equal(expected[i].Width, read[i].Width);
            Assert.Equal(expected[i].Kind, read[i].Kind);
            Assert.Equal(expected[i].Mips, read[i].Mips);
        }
    }

    [Fact]
    public void Texture_array_of_no_images_throws()
    {
        var content = new Content(new MemoryContent());

        Assert.Throws<ArgumentException>(() => content.TextureArray(ReadOnlySpan<GeneratedTexture>.Empty));
        Assert.Empty(content.Store.Items);
    }

    [Fact]
    public void Texture_array_with_a_missing_image_throws_with_the_index()
    {
        var content = new Content(new MemoryContent());
        GeneratedTexture[] layers = [new(1, [10, 20, 30, 255]), null!];

        var problem = Assert.Throws<ArgumentException>(() => content.TextureArray(layers));

        Assert.Contains("layers[1]", problem.Message);
        Assert.Empty(content.Store.Items);
    }

    [Fact]
    public void Texture_array_with_an_image_of_another_size_throws_with_the_index()
    {
        var content = new Content(new MemoryContent());
        GeneratedTexture[] layers = [new(1, [10, 20, 30, 255]), new(1, [40, 50, 60, 255]), new(2, new byte[16])];

        var problem = Assert.Throws<ArgumentException>(() => content.TextureArray(layers));

        Assert.Contains("layers[2] is 2x2", problem.Message);
        Assert.Contains("layers[0] is 1x1", problem.Message);
        Assert.Empty(content.Store.Items);
    }

    [Fact]
    public void Texture_array_with_an_image_filtered_another_way_throws_with_the_index()
    {
        var content = new Content(new MemoryContent());
        GeneratedTexture[] layers =
        [
            new(1, [10, 20, 30, 255]) { Filter = TextureFilter.Nearest },
            new(1, [40, 50, 60, 255]),
        ];

        var problem = Assert.Throws<ArgumentException>(() => content.TextureArray(layers));

        Assert.Contains("layers[1]", problem.Message);
        Assert.Contains("Nearest", problem.Message);
        Assert.Empty(content.Store.Items);
    }

    [Fact]
    public void Texture_array_of_images_filtered_alike_keeps_the_filter()
    {
        var content = new Content(new MemoryContent());
        GeneratedTexture[] layers =
        [
            new(1, [10, 20, 30, 255]) { Filter = TextureFilter.Nearest },
            new(1, [40, 50, 60, 255]) { Filter = TextureFilter.Nearest },
        ];

        var array = content.TextureArray(layers);

        var read = (TextureData[])ItemReads.Prepare(content.Store.Items[array.Index - 1], content.Store.Files);
        Assert.All(read, layer => Assert.Equal(TextureFilter.Nearest, layer.Filter));
    }

    [Fact]
    public void Naming_the_same_file_twice_gives_the_same_ref()
    {
        var content = new Content(Textures("textures/grass.png", "textures/dirt.png"));

        Assert.Equal(content.Texture("textures/grass.png"), content.Texture("textures/grass.png"));
        Assert.NotEqual(content.Texture("textures/grass.png"), content.Texture("textures/dirt.png"));
        Assert.Equal(content.Shader("terrain"), content.Shader("terrain"));
    }

    [Fact]
    public void A_texture_name_that_is_not_cooked_stops_at_once()
    {
        var content = new Content(Textures("textures/grass.png"));

        var problem = Assert.Throws<ContentException>(() => content.Texture("textures/Grass.png"));

        Assert.Equal("textures/Grass.png isn't in the cooked content. Check the name, including its case and extension.", problem.Message);
        Assert.Empty(content.Store.Items);
    }

    /// <summary>Content holding a small PNG under each name.</summary>
    private static MemoryContent Textures(params string[] names)
    {
        var files = new MemoryContent();
        foreach (string name in names)
        {
            files.Add(name, Ui.ImageTests.Png(2, 2));
        }

        return files;
    }

    private const string SmallSize = """{ "rules": [{ "match": "*.material.*", "material": { "size": 16 } }] }""";

    private const string Plain = """
        using Super.Materials;

        public sealed class Plain : MaterialGraph
        {
            public override Material Build() => new Material { Width = 2f };
        }
        """;

    [Fact]
    public void Surface_from_a_graph_has_its_textures_and_width()
    {
        var files = new MemoryContent();
        files["cook.json"] = SmallSize;
        files["plain.material.cs"] = Plain;
        var content = new Content(files);

        var surface = content.Surface("plain.material.cs");

        Assert.Equal(content.Texture("plain.material.cs#color"), surface.ColorTexture);
        Assert.Equal(content.Texture("plain.material.cs#normal"), surface.NormalTexture);
        Assert.Equal(content.Texture("plain.material.cs#surface"), surface.SurfaceTexture);
        Assert.Equal(2f, surface.TileWidth);
        Assert.Equal((Vector3.One, 1f, 1f), (surface.Color, surface.Roughness, surface.Metallic));
    }

    [Fact]
    public void Surface_named_again_is_the_same_one_and_reads_the_material_once()
    {
        var memory = new MemoryContent();
        memory["cook.json"] = SmallSize;
        memory["plain.material.cs"] = Plain;
        var files = new WatchedFiles(memory);
        var content = new Content(files);

        var first = content.Surface("plain.material.cs");
        var second = content.Surface("plain.material.cs");

        Assert.Equal(first, second);
        Assert.Equal(1, files.Reads("plain.material.cs#material"));
    }

    [Fact]
    public void Surface_is_read_again_after_one_of_its_textures_is_unloaded()
    {
        var memory = new MemoryContent();
        memory["cook.json"] = SmallSize;
        memory["plain.material.cs"] = Plain;
        var files = new WatchedFiles(memory);
        var content = new Content(files);
        var first = content.Surface("plain.material.cs");

        content.Unload(first.ColorTexture!.Value);
        var second = content.Surface("plain.material.cs");

        Assert.Equal(2, files.Reads("plain.material.cs#material"));
        Assert.NotEqual(first.ColorTexture, second.ColorTexture);
    }

    [Theory]
    [InlineData("0", "0")]
    [InlineData("-2", "-2")]
    [InlineData("1e39", "Infinity")]
    public void Surface_with_a_width_that_is_not_positive_explains_it(string written, string shown)
    {
        var memory = new MemoryContent();
        memory["cook.json"] = SmallSize;
        memory["plain.material.cs"] = Plain;
        var files = new WatchedFiles(memory);
        files.Replace("plain.material.cs#material", $$"""{ "width": {{written}} }""");
        var content = new Content(files);

        var problem = Assert.Throws<ContentException>(() => content.Surface("plain.material.cs"));

        Assert.Contains($"plain.material.cs#material has a width of {shown} metres; it must be a positive number. Cook it again.", problem.Message);
    }

    /// <summary>Counts the reads of each name, and can hand out other bytes for one.</summary>
    private sealed class WatchedFiles(IContentFiles inner) : IContentFiles
    {
        private readonly Dictionary<string, int> _reads = [];
        private readonly Dictionary<string, byte[]> _replaced = [];

        public int Reads(string name) => _reads.GetValueOrDefault(name);

        public void Replace(string name, string text) => _replaced[name] = System.Text.Encoding.UTF8.GetBytes(text);

        public ContentKind? KindOf(string name) => inner.KindOf(name);

        public IReadOnlyList<string>? List(string folder) => inner.List(folder);

        public byte[] Read(string name)
        {
            _reads[name] = Reads(name) + 1;
            return _replaced.TryGetValue(name, out var bytes) ? bytes : inner.Read(name);
        }

        public Stream OpenObject(string hash) => inner.OpenObject(hash);

        public IReadOnlyList<string> Parts(string name) => inner.Parts(name);
    }

    [Fact]
    public void Surface_of_a_texture_explains_what_a_material_is()
    {
        var files = Textures("a.png");
        var content = new Content(files);

        var problem = Assert.Throws<ContentException>(() => content.Surface("a.png"));

        Assert.Contains("a.png is not a cooked material. Materials are .material.cs and .material.json files.", problem.Message);
    }

    [Fact]
    public void Surface_of_a_missing_name_gives_the_usual_missing_message()
    {
        var content = new Content(new MemoryContent());

        var problem = Assert.Throws<ContentException>(() => content.Surface("nope.material.cs"));

        Assert.Contains("nope.material.cs isn't in the cooked content. Check the name, including its case and extension.", problem.Message);
    }

    [Fact]
    public void IsReady_is_true_without_a_window()
    {
        var content = new Content(new MemoryContent());
        var model = content.Mesh(Mesh(new Surface()));

        Assert.True(content.Models.IsReady(model));
        Assert.True(content.Models.IsReady(ModelRef.Cube));
    }

    [Fact]
    public void Unloaded_model_cannot_be_drawn()
    {
        var content = new Content(new MemoryContent());
        var view = new View { Sources = (content, null) };
        var model = content.Mesh(Mesh(new Surface()));
        view.Begin(0f);
        view.Model(1, model, Matrix4x4.Identity);

        content.Models.Unload(model);

        var problem = Assert.Throws<InvalidOperationException>(() => view.Model(1, model, Matrix4x4.Identity));
        Assert.Contains(model.Index.ToString(), problem.Message);
        Assert.False(content.Models.IsReady(model));
        Assert.Throws<ArgumentException>(() => content.Models.Unload(model));
    }

    [Fact]
    public void Unloaded_texture_cannot_be_named_by_a_mesh_and_naming_it_again_makes_a_new_one()
    {
        var content = new Content(Textures("textures/splat.png"));
        var texture = content.Texture("textures/splat.png");

        content.Unload(texture);

        var problem = Assert.Throws<ArgumentException>(() => content.Mesh(Mesh(new Surface { NormalTexture = texture })));
        Assert.Contains("NormalTexture", problem.Message);
        Assert.NotEqual(texture, content.Texture("textures/splat.png"));
    }

    [Fact]
    public void Unloaded_colour_table_is_let_go_once_and_naming_it_again_makes_a_new_one()
    {
        // A neutral 2-cell table, red changing fastest.
        string cube = "LUT_3D_SIZE 2\n" + string.Concat(Enumerable.Range(0, 8).Select(i => $"{i & 1} {(i >> 1) & 1} {i >> 2}\n"));
        var content = new Content(new MemoryContent().Add("grades/dusk.cube", System.Text.Encoding.UTF8.GetBytes(cube)));
        var lut = content.Lut("grades/dusk.cube");

        content.Unload(lut);

        Assert.True(content.Store.Slots.IsUnloaded(lut.Index));
        var again = Assert.Throws<ArgumentException>(() => content.Unload(lut));
        Assert.Equal($"lut names {lut.Index}, which was unloaded. (Parameter 'lut')", again.Message);
        Assert.NotEqual(lut, content.Lut("grades/dusk.cube"));
    }

    [Theory]
    [InlineData("Height.Map")]
    [InlineData("Detail.ColorTexture")]
    [InlineData("Detail.NormalTexture")]
    [InlineData("Occlusion.Map")]
    public void Mesh_naming_an_unloaded_height_or_detail_texture_says_which(string field)
    {
        var content = new Content(Textures("textures/splat.png"));
        var texture = content.Texture("textures/splat.png");
        content.Unload(texture);

        var problem = Assert.Throws<ArgumentException>(() => content.Mesh(Mesh(Naming(field, texture))));

        Assert.Equal($"{field} names {texture.Index}, which was unloaded. (Parameter '{field}')", problem.Message);
    }

    [Theory]
    [InlineData("Height.Map")]
    [InlineData("Detail.ColorTexture")]
    [InlineData("Detail.NormalTexture")]
    [InlineData("Occlusion.Map")]
    public void Height_or_detail_texture_a_live_mesh_names_cannot_be_unloaded(string field)
    {
        var content = new Content(Textures("textures/splat.png"));
        var texture = content.Texture("textures/splat.png");
        var model = content.Mesh(Mesh(Naming(field, texture)));

        var problem = Assert.Throws<InvalidOperationException>(() => content.Unload(texture));

        Assert.Equal($"Texture {texture.Index} is still named by model {model.Index}. Unload the model first.", problem.Message);
    }

    private static Surface Naming(string field, TextureRef texture) => field switch
    {
        "Height.Map" => new Surface { Height = new HeightMap(texture, 0.02f) },
        "Detail.ColorTexture" => new Surface { Detail = new DetailMap { ColorTexture = texture } },
        "Detail.NormalTexture" => new Surface { Detail = new DetailMap { NormalTexture = texture } },
        "Occlusion.Map" => new Surface { Occlusion = new OcclusionMap(texture) },
        _ => throw new ArgumentException($"No surface field {field}.", nameof(field)),
    };

    [Fact]
    public void Texture_a_live_mesh_names_cannot_be_unloaded_until_the_mesh_is()
    {
        var content = new Content(Textures("textures/splat.png"));
        var texture = content.Texture("textures/splat.png");
        var model = content.Mesh(Mesh(new Surface { Shader = new SurfaceShader(content.Shader("terrain")) { Textures = [texture] } }));

        var problem = Assert.Throws<InvalidOperationException>(() => content.Unload(texture));
        Assert.Contains(model.Index.ToString(), problem.Message);

        content.Models.Unload(model);
        content.Unload(texture);

        Assert.True(content.Store.Slots.IsUnloaded(texture.Index));
    }

    [Fact]
    public void Unloaded_items_let_go_of_their_data()
    {
        var content = new Content(Textures("textures/splat.png"));
        var texture = content.Texture("textures/splat.png");
        var model = content.Mesh(Mesh(new Surface { ColorTexture = texture }));

        content.Models.Unload(model);
        content.Unload(texture);

        Assert.IsType<UnloadedItem>(content.Store.Items[model.Index - 1]);
        Assert.IsType<UnloadedItem>(content.Store.Items[texture.Index - 1]);
        Assert.Throws<ArgumentException>(() => content.Unload(texture));
    }

    private static readonly byte[] TinyPixels = TinyRamp();

    private static byte[] TinyRamp()
    {
        byte[] pixels = new byte[4 * 4 * 4];
        for (int i = 0; i < 16; i++)
        {
            pixels[i * 4] = (byte)(i * 16);
            pixels[i * 4 + 1] = 40;
            pixels[i * 4 + 2] = 200;
            pixels[i * 4 + 3] = 255;
        }

        return pixels;
    }

    /// <summary>Cooks a 4x4 linear PNG in memory with the texture settings given, and loads it as the renderer would.</summary>
    private static TextureData LoadTinyTexture(string settings)
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        string path = Path.Combine(folder, "tiny.png");
        PngFile.Write(path, TinyPixels, 4, 4);
        var files = new MemoryContent { ["textures/cook.json"] = "{ \"rules\": [{ \"match\": \"*.png\", \"texture\": " + settings + " }] }" };
        files.Add("textures/tiny.png", File.ReadAllBytes(path));
        Directory.Delete(folder, recursive: true);
        var content = new Content(files);
        var texture = content.Texture("textures/tiny.png");

        return ItemReads.LoadTexture((TextureItem)content.Store.Items[texture.Index - 1]);
    }

    [Fact]
    public void Uncompressed_texture_from_png_in_memory_decodes_and_gets_its_mips_built()
    {
        var data = LoadTinyTexture("{ \"linear\": true, \"compressTextures\": false }");

        Assert.Equal(4, data.Width);
        Assert.Equal(4, data.Height);
        Assert.Equal(TextureKind.Linear, data.Kind);
        Assert.Equal(TextureFormat.Rgba8, data.Format);
        Assert.Equal(3, data.Mips.Length);
        Assert.Equal(TinyPixels, data.Mips[0]);
        Assert.Equal(4, data.Mips[2].Length);
    }

    [Fact]
    public void Compressed_texture_from_png_in_memory_loads_as_bc7_with_its_cooked_mips()
    {
        var data = LoadTinyTexture("{ \"linear\": true }");

        Assert.Equal((4, 4, TextureKind.Linear), (data.Width, data.Height, data.Kind));
        Assert.Equal(TextureFormat.Bc7, data.Format);

        // 4x4, 2x2 and 1x1: one 16-byte block each.
        Assert.Equal([16, 16, 16], data.Mips.Select(mip => mip.Length));
    }

    [Fact]
    public void Legacy_generated_mesh_still_works()
    {
        var content = new Content(new MemoryContent());
        var texture = new GeneratedTexture(2, new byte[16]);

        var mesh = new GeneratedMesh(Triangle, Indices, texture, 0.9f);
        var model = content.Mesh(mesh);

        Assert.Equal(0.9f, mesh.Surface.Roughness);
        Assert.Equal(Vector3.One, mesh.Surface.Color);
        Assert.Same(texture, mesh.OwnedTexture);
        Assert.True(mesh.Simplify);
        Assert.True(content.Models.IsReady(model));
    }

    /// <summary>A two-metre square of two triangles, made by hand so its second UVs are all zero, unlike the shapes'.</summary>
    private static GeneratedMesh Plane() => new(
        [
            new(new Vector3(-1f, 0f, -1f), Vector3.UnitY, new Vector4(1f, 0f, 0f, 1f), new Vector2(0f, 0f)),
            new(new Vector3(1f, 0f, -1f), Vector3.UnitY, new Vector4(1f, 0f, 0f, 1f), new Vector2(1f, 0f)),
            new(new Vector3(1f, 0f, 1f), Vector3.UnitY, new Vector4(1f, 0f, 0f, 1f), new Vector2(1f, 1f)),
            new(new Vector3(-1f, 0f, 1f), Vector3.UnitY, new Vector4(1f, 0f, 0f, 1f), new Vector2(0f, 1f)),
        ],
        [0, 2, 1, 0, 3, 2],
        new Surface());

    /// <summary>The vertices the window would upload for a model: those of the item the content keeps for it.</summary>
    private static Vertex[] Uploaded(Content content, ModelRef model) => ((GeneratedMesh)content.Store.Items[model.Index - 1]).Vertices;

    /// <summary>Gives the view's last draw its bake ids as the next render would, with one half-metre part.</summary>
    private static void DressLastDraw(View view, Content content)
    {
        ref readonly var draw = ref view.Drawn[^1];
        var shown = new DrawItem[1];
        BakeSphere[] bounds = [new(Vector3.Zero, 0.5f)];
        DressedDraws.Dress(shown, in draw, default, bounds, new DressContext(content, new BakeIdAreas(view.Indirect.BakedSpace, view.Indirect.PlacedBakedChunks, new BakeIdScratch())));
    }

    [Fact]
    public void Static_code_mesh_gets_second_uvs()
    {
        var content = new Content(new MemoryContent());

        var model = content.Mesh(Plane(), isStatic: true);

        var vertices = Uploaded(content, model);
        Assert.Contains(vertices, vertex => vertex.Uv2 != Vector2.Zero);
        Assert.All(vertices, vertex =>
        {
            Assert.InRange(vertex.Uv2.X, 0f, 1f);
            Assert.InRange(vertex.Uv2.Y, 0f, 1f);
        });
    }

    [Fact]
    public void Dynamic_code_mesh_keeps_its_uvs()
    {
        var content = new Content(new MemoryContent());
        var mesh = Plane();

        var model = content.Mesh(mesh);

        Assert.Same(mesh.Vertices, Uploaded(content, model));
        Assert.All(Uploaded(content, model), vertex => Assert.Equal(Vector2.Zero, vertex.Uv2));
    }

    [Fact]
    public void Code_mesh_drawn_static_without_being_made_static_is_explained()
    {
        var content = new Content(new MemoryContent());
        var model = content.Mesh(Plane());
        var view = new View();
        view.Begin(0f);
        view.Model(1, model, Matrix4x4.Identity, new ModelOptions { Static = true });

        var problem = Assert.Throws<InvalidOperationException>(() => DressLastDraw(view, content));

        Assert.Equal(
            $"Model {model.Index} is a mesh made in code and drawn static, but it wasn't made static, so it has no lightmap UVs. Pass isStatic: true to Content.Mesh.",
            problem.Message);
    }

    [Fact]
    public void Dynamic_mesh_drawn_static_is_explained()
    {
        var content = new Content(new MemoryContent());
        var mesh = content.Models.DynamicMesh(new Surface());
        var view = new View();
        view.Begin(0f);
        view.Model(1, mesh.Model, Matrix4x4.Identity, new ModelOptions { Static = true });

        var problem = Assert.Throws<InvalidOperationException>(() => DressLastDraw(view, content));

        Assert.Equal(
            $"Model {mesh.Model.Index} is a dynamic mesh and drawn static, but a dynamic mesh changes, so it can't be baked. Draw it without isStatic.",
            problem.Message);
    }

    [Fact]
    public void Code_mesh_made_static_can_be_drawn_static()
    {
        var content = new Content(new MemoryContent());
        var model = content.Mesh(Plane(), isStatic: true);
        var view = new View();
        view.Begin(0f);
        view.Model(1, model, Matrix4x4.Identity, new ModelOptions { Static = true });

        DressLastDraw(view, content);
    }

    [Fact]
    public void Static_code_mesh_identity_includes_its_second_uvs()
    {
        var content = new Content(new MemoryContent());
        var mesh = Plane();

        var dynamic = content.Mesh(mesh);
        var made = content.Mesh(mesh, isStatic: true);

        Assert.NotEqual(content.Store.IdentityOf(dynamic), content.Store.IdentityOf(made));
    }

    [Fact]
    public void From_pixels_builds_a_full_mip_chain_and_keeps_normals_unit_length()
    {
        byte[] pixels = new byte[2 * 2 * 4];
        for (int i = 0; i < 4; i++)
        {
            // Two unit normals leaning left, two leaning right, about (∓0.6, 0, 0.8). Their average is
            // (0, 0, 0.8), 0.8 long, which only renormalising brings back to straight up at full blue.
            pixels[i * 4] = (byte)(i < 2 ? 51 : 204);
            pixels[i * 4 + 1] = 128;
            pixels[i * 4 + 2] = 230;
            pixels[i * 4 + 3] = 255;
        }

        var normals = TextureData.FromPixels(2, 2, TextureKind.Linear, pixels, normalMap: true);
        var colours = TextureData.FromPixels(2, 2, TextureKind.Linear, pixels, normalMap: false);

        Assert.Equal(2, normals.Mips.Length);
        Assert.Equal(4, normals.Mips[1].Length);
        Assert.InRange(normals.Mips[1][2], 250, 255);
        Assert.InRange(colours.Mips[1][2], 228, 232);
    }

    [Fact]
    public void Cooked_hash_is_the_manifest_hash()
    {
        string root = Directory.CreateTempSubdirectory().FullName;
        string cooked = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, "axe.json"), "{ \"id\": \"axe\", \"power\": 3 }");
            IContentFiles files = CookedTemp.Cook(root, cooked);
            // Objects are kept under their SHA-256, so the hash of the cooked bytes is the manifest's.
            string expected = Convert.ToHexStringLower(SHA256.HashData(files.Read("axe.json")));

            // With every object gone, only the manifest is left to answer.
            foreach (string file in Directory.EnumerateFiles(cooked, "*", SearchOption.AllDirectories))
            {
                if (Path.GetFileName(file) != ContentManifest.FileName)
                {
                    File.Delete(file);
                }
            }

            Assert.Throws<FileNotFoundException>(() => files.Read("axe.json"));
            Assert.Equal(expected, files.HashOf("axe.json"));
            var missing = Assert.Throws<FileNotFoundException>(() => files.HashOf("bow.json"));
            Assert.Contains("bow.json isn't in the cooked content", missing.Message);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
            Directory.Delete(cooked, recursive: true);
        }
    }

    [Fact]
    public void Default_hash_is_the_files_sha256()
    {
        IContentFiles files = new AbcFiles();

        // SHA-256 of "abc", from FIPS 180-2.
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", files.HashOf("notes.txt"));
    }

    /// <summary>Content files that only say what <see cref="IContentFiles"/> requires, so its own default hash answers.</summary>
    private sealed class AbcFiles : IContentFiles
    {
        public ContentKind? KindOf(string name) => ContentKind.Data;

        public IReadOnlyList<string>? List(string folder) => null;

        public byte[] Read(string name) => "abc"u8.ToArray();
    }
}
