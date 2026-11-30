using System.Numerics;
using Rendition;
using Super.Cook.Models;

namespace Super.Cook.Tests;

/// <summary>Colours named in <c>palette.json</c> at the content's root, used by sidecars and material graphs.</summary>
public sealed class PaletteTests : TempFolders
{
    private const string Palette = """{ "grass": "#9DBF4E", "rust": "#FF8000" }""";

    // The model in props/, with a material called bark, and a graph in materials/ at the root.
    private string Folder(string rule, string? palette = Palette, string? graph = null)
    {
        string src = Temp();
        Directory.CreateDirectory(Path.Combine(src, "props"));
        TinyGltf.Write(Path.Combine(src, "props"), "a.gltf", "bark", ["a"], uvs2: [0.1f, 0.1f, 0.9f, 0.1f, 0.1f, 0.9f]);
        File.WriteAllText(Path.Combine(src, "props", "a.gltf.cook.json"), $$"""{ "compressTextures": false, "materials": [ {{rule}} ] }""");
        if (palette is not null)
        {
            File.WriteAllText(Path.Combine(src, "palette.json"), palette);
        }

        if (graph is not null)
        {
            Directory.CreateDirectory(Path.Combine(src, "materials"));
            File.WriteAllText(Path.Combine(src, "cook.json"), """{ "rules": [ { "match": "**/*.material.*", "cook": false } ] }""");
            File.WriteAllText(Path.Combine(src, "materials", "named.material.cs"), graph);
        }

        return src;
    }

    private static CookResult Cook(string src, MemoryStore store, string? cache = null) =>
        new CookPipeline(ModelCookers.All, new CookOptions(CacheFolder: cache)).Cook([new FolderRoot(src)], store);

    private static ModelData Model(MemoryStore store) =>
        ModelFile.Read(new MemoryStream(ModelCookers.StandAlone(store, store.Manifest.Assets["props/a.gltf"].Hash, "props/a.gltf")), "props/a.gltf");

    private static ModelData Cooked(string src)
    {
        var store = new MemoryStore();
        var result = Cook(src, store);
        Assert.True(result.Succeeded, string.Join("; ", result.Problems));
        return Model(store);
    }

    private static string ErrorOf(string src)
    {
        var result = Cook(src, new MemoryStore());
        Assert.False(result.Succeeded);
        return Assert.Single(result.Problems, p => p.IsError).Message;
    }

    private static void Near(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < 1e-4f, $"{actual}, not {expected}");

    private static Vector3 Linear(string hex) => Super.Color.Hex(hex).Linear;

    [Fact]
    public void A_sidecar_colour_can_name_a_palette_colour_and_comes_out_as_light()
    {
        var model = Cooked(Folder("""{ "match": "bark", "color": "grass", "emissiveColor": "rust" }"""));

        var bark = model.Materials[Assert.Single(model.Parts).Material];
        Near(Linear("#9DBF4E"), new Vector3(bark.BaseColor.X, bark.BaseColor.Y, bark.BaseColor.Z));
        Near(Linear("#FF8000"), bark.Emissive);
    }

    [Fact]
    public void A_wear_colour_by_name_is_read_as_written_like_its_numbers()
    {
        var model = Cooked(Folder("""{ "match": "bark", "bakeMasks": true, "wear": { "color": "rust", "amount": 0.5 } }"""));

        // Wear colours are sRGB in a sidecar, and the cooker makes them light, so the name gives what its numbers would.
        var mask = model.MaskOf(Assert.Single(model.Parts).Material);
        Assert.NotNull(mask);
        Near(Linear("#FF8000"), mask.Wear.Color);
    }

    [Fact]
    public void A_name_the_palette_lacks_is_an_error_naming_the_file()
    {
        string message = ErrorOf(Folder("""{ "match": "bark", "color": "moss" }"""));

        Assert.Contains("props/a.gltf", message);
        Assert.Contains("\"moss\"", message);
        Assert.Contains("palette.json", message);
        Assert.Contains("grass, rust", message);
    }

    [Fact]
    public void A_name_without_a_palette_is_an_error()
    {
        string message = ErrorOf(Folder("""{ "match": "bark", "color": "grass" }""", palette: null));

        Assert.Contains("no palette.json", message);
    }

    [Fact]
    public void A_palette_that_isnt_hex_colours_is_an_error_naming_the_file()
    {
        string message = ErrorOf(Folder("""{ "match": "bark", "color": "grass" }""", palette: """{ "grass": "green" }"""));

        Assert.Contains("palette.json", message);
        Assert.Contains("grass", message);
    }

    [Fact]
    public void Changing_the_palette_cooks_the_models_that_name_it_again()
    {
        string src = Folder("""{ "match": "bark", "color": "grass" }""");
        string cache = Temp();
        Assert.True(Cook(src, new MemoryStore(), cache).Succeeded);

        File.WriteAllText(Path.Combine(src, "palette.json"), """{ "grass": "#FF0000", "rust": "#FF8000" }""");
        var store = new MemoryStore();
        var result = Cook(src, store, cache);

        Assert.True(result.Succeeded, string.Join("; ", result.Problems));
        var bark = Model(store).Materials[0];
        Near(Linear("#FF0000"), new Vector3(bark.BaseColor.X, bark.BaseColor.Y, bark.BaseColor.Z));
    }

    private const string NamedGraph = """
        using Super.Materials;

        public sealed class Named : MaterialGraph
        {
            public override Material Build() => new Material { Color = Palette("grass") };
        }
        """;

    [Fact]
    public void A_graph_reads_a_palette_colour_by_name()
    {
        var model = Cooked(Folder("""{ "match": "bark", "graph": "../materials/named.material.cs", "graphSize": 16 }""", graph: NamedGraph));

        var bark = model.Materials[Assert.Single(model.Parts).Material];
        var pixels = model.Textures[bark.BaseColorTexture].Mips[0];
        // Graph colours are as stored, so the texture holds the hex values: 9D BF 4E.
        Assert.InRange(pixels[0], 0x9D - 1, 0x9D + 1);
        Assert.InRange(pixels[1], 0xBF - 1, 0xBF + 1);
        Assert.InRange(pixels[2], 0x4E - 1, 0x4E + 1);
    }

    [Fact]
    public void A_graph_naming_a_colour_the_palette_lacks_fails_naming_the_file()
    {
        string message = ErrorOf(Folder("""{ "match": "bark", "graph": "../materials/named.material.cs", "graphSize": 16 }""",
            palette: """{ "rust": "#FF8000" }""", graph: NamedGraph));

        Assert.Contains("palette.json", message);
        Assert.Contains("\"grass\"", message);
        Assert.Contains("named.material.cs line 5", message);
    }
}
