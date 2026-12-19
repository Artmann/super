using System.Numerics;
using System.Text.Json.Nodes;
using Rendition;
using Super.Cook.Models;

namespace Super.Cook.Tests;

/// <summary>Material rules written once in a folder's <c>cook.json</c> for every model below it.</summary>
public sealed class SharedMaterialRuleTests : TempFolders
{
    private static readonly HashSet<string> Cookers = ["model"];

    private static readonly Dictionary<string, IReadOnlyList<SettingsList>> Lists = new()
    {
        ["model"] = [new SettingsList("materials", ["graph", "shaderTextures", "toon.ramp"])],
    };

    private static JsonArray Materials(MemoryRoot root, string name)
    {
        var settings = new CookSettings([root], Cookers, Lists);
        Assert.Empty(settings.Problems);
        return settings.For(new SourceFile(root, name), "model").Settings["materials"]!.AsArray();
    }

    private static string[] Matches(JsonArray materials) => [.. materials.Select(rule => rule!["match"]!.GetValue<string>())];

    [Fact]
    public void The_lists_add_up_with_the_sidecar_first_then_the_deepest_cook_json()
    {
        var root = new MemoryRoot
        {
            ["cook.json"] = """
                { "rules": [
                    { "match": "**/*.gltf", "model": { "materials": [ { "match": "root-early" } ] } },
                    { "match": "**/*.gltf", "model": { "materials": [ { "match": "root-late" } ] } },
                ] }
                """,
            ["props/cook.json"] = """{ "rules": [ { "match": "**", "model": { "materials": [ { "match": "props" } ] } } ] }""",
            ["props/barrels/cook.json"] = """{ "rules": [ { "match": "*.gltf", "model": { "materials": [ { "match": "barrels" } ] } } ] }""",
            ["props/barrels/a.gltf.cook.json"] = """{ "materials": [ { "match": "sidecar-1" }, { "match": "sidecar-2" } ] }""",
        };

        Assert.Equal(["sidecar-1", "sidecar-2", "barrels", "props", "root-late", "root-early"], Matches(Materials(root, "props/barrels/a.gltf")));
    }

    [Fact]
    public void Paths_in_a_cook_json_are_rewritten_from_the_models_folder()
    {
        var root = new MemoryRoot
        {
            ["cook.json"] = """
                { "rules": [ { "match": "**/*.gltf", "model": { "materials": [
                    { "match": "wood", "graph": "materials/wood.material.cs", "shaderTextures": [ "a.png", "*1" ], "toon": { "ramp": "ramps/warm.png" } }
                ] } } ] }
                """,
            ["props/barrels/a.gltf.cook.json"] = """{ "materials": [ { "match": "iron", "graph": "iron.material.cs" } ] }""",
        };

        var materials = Materials(root, "props/barrels/a.gltf");

        // The sidecar's paths are already from the model's folder.
        Assert.Equal("iron.material.cs", materials[0]!["graph"]!.GetValue<string>());
        Assert.Equal("../../materials/wood.material.cs", materials[1]!["graph"]!.GetValue<string>());
        Assert.Equal("../../ramps/warm.png", materials[1]!["toon"]!["ramp"]!.GetValue<string>());
        // A name such as *1 is an image inside the model file, not a path.
        Assert.Equal(["../../a.png", "*1"], materials[1]!["shaderTextures"]!.AsArray().Select(path => path!.GetValue<string>()));
    }

    [Fact]
    public void A_list_setting_that_isnt_a_list_replaces_what_came_before()
    {
        var root = new MemoryRoot
        {
            ["cook.json"] = """{ "rules": [ { "match": "*.gltf", "model": { "materials": [ { "match": "wood" } ] } } ] }""",
            ["a.gltf.cook.json"] = """{ "materials": { "match": "iron" } }""",
        };
        var settings = new CookSettings([root], Cookers, Lists);

        var values = settings.For(new SourceFile(root, "a.gltf"), "model").Settings;

        Assert.IsType<JsonObject>(values["materials"]);
    }

    // The model in props/barrels/, with a material called bark, and a graph in materials/ at the root.
    private string Folder(Dictionary<string, string> files)
    {
        string src = Temp();
        Directory.CreateDirectory(Path.Combine(src, "props", "barrels"));
        Directory.CreateDirectory(Path.Combine(src, "materials"));
        TinyGltf.Write(Path.Combine(src, "props", "barrels"), "a.gltf", "bark", ["a"]);
        File.WriteAllText(Path.Combine(src, "materials", "flat.material.cs"), """
            using Super.Materials;

            public sealed class Flat : MaterialGraph
            {
                public override Material Build() => new Material { Width = 2f, Color = Rgb.Of(1f, 0f, 0f) };
            }
            """);
        foreach (var (name, text) in files)
        {
            File.WriteAllText(Path.Combine(src, name), text);
        }

        return src;
    }

    private static ModelMaterial Bark(string src)
    {
        var store = new MemoryStore();
        var result = new CookPipeline(ModelCookers.All, new CookOptions()).Cook([new FolderRoot(src)], store);
        Assert.True(result.Succeeded, string.Join("; ", result.Problems));
        var entry = store.Manifest.Assets["props/barrels/a.gltf"];
        var model = ModelFile.Read(new MemoryStream(store.Get(entry.Hash)), entry.Hash,
            hash => TextureData.Read(new MemoryStream(store.Get(hash)), hash), mesh => new MemoryStream(store.Get(mesh)));
        return model.Materials[Assert.Single(model.Parts).Material];
    }

    private static string Root(string models) => $$"""
        { "rules": [
            { "match": "**/*.material.*", "cook": false },
            { "match": "**/*.gltf", "model": { "compressTextures": false, "materials": [ {{models}} ] } },
        ] }
        """;

    [Fact]
    public void A_rule_in_a_folders_cook_json_reaches_a_model_below_it()
    {
        var bark = Bark(Folder(new() { ["cook.json"] = Root("""{ "match": "bark", "roughness": 0.25 }""") }));

        Assert.Equal(0.25f, bark.Roughness);
    }

    [Fact]
    public void The_sidecars_rule_beats_the_folders()
    {
        var bark = Bark(Folder(new()
        {
            ["cook.json"] = Root("""{ "match": "bark", "roughness": 0.25 }"""),
            [Path.Combine("props", "barrels", "a.gltf.cook.json")] = """{ "materials": [ { "match": "bark", "roughness": 0.75 } ] }""",
        }));

        Assert.Equal(0.75f, bark.Roughness);
    }

    [Fact]
    public void A_deeper_cook_jsons_rule_beats_a_shallower_ones()
    {
        var bark = Bark(Folder(new()
        {
            ["cook.json"] = Root("""{ "match": "bark", "roughness": 0.25 }"""),
            [Path.Combine("props", "cook.json")] = """{ "rules": [ { "match": "**", "model": { "materials": [ { "match": "bark", "roughness": 0.5 } ] } } ] }""",
        }));

        Assert.Equal(0.5f, bark.Roughness);
    }

    [Fact]
    public void A_graph_path_in_a_cook_json_is_from_its_folder()
    {
        var bark = Bark(Folder(new() { ["cook.json"] = Root("""{ "match": "bark", "graph": "materials/flat.material.cs", "graphSize": 16 }""") }));

        Assert.NotEqual(-1, bark.BaseColorTexture);
    }

    [Fact]
    public void Changing_a_folders_rule_cooks_the_model_again()
    {
        string src = Folder(new() { ["cook.json"] = Root("""{ "match": "bark", "roughness": 0.25 }""") });
        string cache = Temp();
        var first = new CookPipeline(ModelCookers.All, new CookOptions(CacheFolder: cache)).Cook([new FolderRoot(src)], new MemoryStore());
        Assert.True(first.Succeeded, string.Join("; ", first.Problems));

        File.WriteAllText(Path.Combine(src, "cook.json"), Root("""{ "match": "bark", "roughness": 0.5 }"""));
        var store = new MemoryStore();
        var second = new CookPipeline(ModelCookers.All, new CookOptions(CacheFolder: cache)).Cook([new FolderRoot(src)], store);

        Assert.True(second.Succeeded, string.Join("; ", second.Problems));
        var entry = store.Manifest.Assets["props/barrels/a.gltf"];
        var model = ModelFile.Read(new MemoryStream(store.Get(entry.Hash)), entry.Hash, hash => TextureData.Read(new MemoryStream(store.Get(hash)), hash), mesh => new MemoryStream(store.Get(mesh)));
        Assert.Equal(0.5f, model.Materials[0].Roughness);
    }
}
