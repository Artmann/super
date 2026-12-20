using System.Numerics;
using System.Text.Json.Nodes;
using Rendition;
using Super.Cook.Models;

namespace Super.Cook.Tests;

public sealed class MetreUvTests : TempFolders
{
    // Two islands in one mesh, packed at different scales as a quick unwrap leaves them. The first is a 1 m square of two
    // triangles sharing an edge, packed into a quarter of a unit of UV. The second is a triangle 2 m on a side, packed
    // into a tenth.
    private static readonly float[] Positions =
    [
        0f, 0f, 0f, 1f, 0f, 0f, 1f, 1f, 0f, 0f, 1f, 0f,
        3f, 0f, 0f, 5f, 0f, 0f, 3f, 2f, 0f,
    ];

    private static readonly float[] Uvs =
    [
        0f, 0f, 0.25f, 0f, 0.25f, 0.25f, 0f, 0.25f,
        0.5f, 0.5f, 0.6f, 0.5f, 0.5f, 0.6f,
    ];

    private static readonly ushort[] Triangles = [0, 1, 2, 0, 2, 3, 4, 5, 6];

    /// <param name="centimetres">
    /// Makes the model a rig authored in centimetres, the way Blender exports one without applying its unit scale: the
    /// positions are a hundred times bigger, and the armature holding the mesh and its one joint scales them back down.
    /// A rig's meshes aren't flattened, so the cook only gets to metres when it moves them to the rest pose.
    /// </param>
    private string Folder(string rule, string? graph = null, bool centimetres = false, string settings = "")
    {
        string src = Temp();
        Directory.CreateDirectory(Path.Combine(src, "models"));
        var gltf = new GltfBuilder();
        float unit = centimetres ? 100f : 1f;
        int position = gltf.Accessor(GltfBuilder.Floats([.. Positions.Select(p => p * unit)]), 5126, 7, "VEC3", [0f, 0f, 0f], [5f * unit, 2f * unit, 0f]);
        int uv = gltf.Accessor(GltfBuilder.Floats(Uvs), 5126, 7, "VEC2");
        int indices = gltf.Accessor(GltfBuilder.Shorts(Triangles), 5123, Triangles.Length, "SCALAR");
        var attributes = new JsonObject { ["POSITION"] = position, ["TEXCOORD_0"] = uv };
        var parts = new JsonObject
        {
            ["nodes"] = new JsonArray(new JsonObject { ["name"] = "islands", ["mesh"] = 0 }),
            ["meshes"] = new JsonArray(new JsonObject
            {
                ["name"] = "islands",
                ["primitives"] = new JsonArray(new JsonObject
                {
                    ["attributes"] = attributes,
                    ["indices"] = indices,
                    ["material"] = 0,
                }),
            }),
            ["materials"] = new JsonArray(new JsonObject { ["name"] = "bark" }),
        };
        if (centimetres)
        {
            attributes["JOINTS_0"] = gltf.Accessor(GltfBuilder.Shorts(new ushort[7 * 4]), 5123, 7, "VEC4");
            attributes["WEIGHTS_0"] = gltf.Accessor(GltfBuilder.Floats([.. Enumerable.Range(0, 7).SelectMany(_ => new[] { 1f, 0f, 0f, 0f })]), 5126, 7, "VEC4");
            int inverseBind = gltf.Accessor(GltfBuilder.Floats([1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f]), 5126, 1, "MAT4");
            parts["nodes"] = new JsonArray(
                new JsonObject { ["name"] = "armature", ["scale"] = new JsonArray(0.01f, 0.01f, 0.01f), ["children"] = new JsonArray(1, 2) },
                new JsonObject { ["name"] = "root" },
                new JsonObject { ["name"] = "islands", ["mesh"] = 0, ["skin"] = 0 });
            parts["skins"] = new JsonArray(new JsonObject { ["joints"] = new JsonArray(1), ["inverseBindMatrices"] = inverseBind });
        }

        gltf.Write(Path.Combine(src, "models", "islands.gltf"), parts);
        if (graph is not null)
        {
            Directory.CreateDirectory(Path.Combine(src, "materials"));
            File.WriteAllText(Path.Combine(src, "cook.json"), """{ "rules": [ { "match": "**/*.material.*", "cook": false } ] }""");
            File.WriteAllText(Path.Combine(src, "materials", "flat.material.cs"), graph);
        }

        File.WriteAllText(Path.Combine(src, "models", "islands.gltf.cook.json"),
            $$"""{ "compressTextures": false, {{settings}} "materials": [ {{rule}} ] }""");
        return src;
    }

    private static ModelData Cook(string src)
    {
        var store = new MemoryStore();
        var result = new CookPipeline(ModelCookers.All, new CookOptions()).Cook([new FolderRoot(src)], store);
        Assert.True(result.Succeeded, string.Join("; ", result.Problems));
        var entry = store.Manifest.Assets["models/islands.gltf"];
        return ModelFile.Read(new MemoryStream(store.Get(entry.Hash)), entry.Hash,
            hash => TextureData.Read(new MemoryStream(store.Get(hash)), hash), mesh => new MemoryStream(store.Get(mesh)));
    }

    // The vertex at a corner of the file's triangles. Cooking centres the model, so corners are found by their place
    // relative to the first one.
    private static Vector2 UvAt(ModelData model, float x, float y)
    {
        var origin = new Vector3(model.Vertices.Min(v => v.Position.X), model.Vertices.Min(v => v.Position.Y), 0f);
        return model.Vertices.First(v => Vector2.Distance(new Vector2(v.Position.X - origin.X, v.Position.Y - origin.Y), new Vector2(x, y)) < 1e-4f).Uv;
    }

    private static void Near(Vector2 expected, Vector2 actual) =>
        Assert.True(Vector2.Distance(expected, actual) < 1e-4f, $"{actual}, not {expected}");

    [Fact]
    public void Each_island_is_scaled_about_its_centre_to_a_unit_of_uv_per_metre()
    {
        var model = Cook(Folder("""{ "match": "bark", "metreUvs": true }"""));

        // The square was a quarter unit across around (0.125, 0.125), and is now one unit, so four times as big.
        Near(new Vector2(-0.375f, -0.375f), UvAt(model, 0f, 0f));
        Near(new Vector2(0.625f, -0.375f), UvAt(model, 1f, 0f));
        Near(new Vector2(0.625f, 0.625f), UvAt(model, 1f, 1f));

        // The triangle was a tenth across around (0.55, 0.55), and is now two units, so twenty times as big.
        Near(new Vector2(-0.45f, -0.45f), UvAt(model, 3f, 0f));
        Near(new Vector2(1.55f, -0.45f), UvAt(model, 5f, 0f));
        Near(new Vector2(-0.45f, 1.55f), UvAt(model, 3f, 2f));
    }

    [Fact]
    public void A_model_made_in_centimetres_gets_a_unit_of_uv_per_metre_not_per_centimetre()
    {
        var model = Cook(Folder("""{ "match": "bark", "metreUvs": true }""", centimetres: true));

        // The same as the model made in metres: the square four times as big, the triangle twenty.
        Near(new Vector2(-0.375f, -0.375f), UvAt(model, 0f, 0f));
        Near(new Vector2(0.625f, 0.625f), UvAt(model, 1f, 1f));
        Near(new Vector2(1.55f, -0.45f), UvAt(model, 5f, 0f));
    }

    [Fact]
    public void Metres_are_measured_after_the_target_length_scales_the_model()
    {
        // The model is 5 m long and scaled to 10, so the square is 2 m across and covers two units of UV, and the
        // triangle is 4 m on a side and covers four.
        var model = Cook(Folder("""{ "match": "bark", "metreUvs": true }""", settings: "\"targetLength\": 10,"));

        Near(new Vector2(-0.875f, -0.875f), UvAt(model, 0f, 0f));
        Near(new Vector2(1.125f, 1.125f), UvAt(model, 2f, 2f));
        Near(new Vector2(-1.45f, -1.45f), UvAt(model, 6f, 0f));
    }

    [Fact]
    public void Without_the_option_the_islands_keep_their_scale()
    {
        var model = Cook(Folder("""{ "match": "bark", "roughness": 0.5 }"""));

        Near(new Vector2(0.25f, 0.25f), UvAt(model, 1f, 1f));
        Near(new Vector2(0.6f, 0.5f), UvAt(model, 5f, 0f));
    }

    [Fact]
    public void A_graph_divides_the_metres_by_its_width()
    {
        // The graph is 2 m wide. u is halved, and v is halved as measured up from the bottom: 1 - (1 - v) / 2.
        var model = Cook(Folder("""{ "match": "bark", "metreUvs": true, "graph": "../materials/flat.material.cs", "graphSize": 16 }""",
            """
            using Super.Materials;

            public sealed class Flat : MaterialGraph
            {
                public override Material Build() => new Material { Width = 2f, Color = Rgb.Of(1f, 0f, 0f) };
            }
            """));

        Near(new Vector2(0.625f / 2f, 1f - (1f + 0.375f) / 2f), UvAt(model, 1f, 0f));
        Near(new Vector2(1.55f / 2f, 1f - (1f + 0.45f) / 2f), UvAt(model, 5f, 0f));
    }
}
