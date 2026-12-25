using System.Numerics;
using System.Text.Json.Nodes;
using Rendition;
using Super.Cook.Models;

namespace Super.Cook.Tests;

public sealed class ModelMorphTests : TempFolders
{
    [Fact]
    public void Keeps_only_what_a_target_moves_where_the_model_puts_it()
    {
        // A flat triangle on a node twice as large and turned a quarter about y, so the target's metre along x
        // becomes two along -z. Only its second corner moves: the thousandth of a
        // millimetre "still" is off by, as exporters leave behind, isn't kept.
        string folder = Temp();
        WriteTriangle(folder);
        var model = Cook(folder, "bump.gltf", """{ "keepOrigin": true }""");

        Assert.Equal(["bump", "still"], model.Morphs!.Names);
        var delta = Assert.Single(model.Morphs.Deltas);
        Assert.Equal(0, delta.Target);
        AssertNear(new Vector3(0f, 0f, -2f), model.Vertices[delta.Vertex].Position);
        AssertNear(new Vector3(0f, 0f, -2f), delta.Position);
        Assert.Null(model.Skeleton);
        Assert.All(model.Vertices, vertex => Assert.Equal((0u, 255u), (vertex.Joints & 0xFF, vertex.Weights)));
    }

    [Fact]
    public void Reads_shapes_and_their_curves_from_an_FBX_file()
    {
        // Blender wrote it: a triangle on one bone, whose "wide" moves a corner half a metre along x and whose "tall"
        // moves another two metres up, to 0.8 of the way at half a second and back. FBX counts in centimetres, so it's
        // scaled back to the metre it is long.
        string folder = Temp();
        File.Copy(InRepository("tests", "Super.Cook.Tests", "art", "morph.fbx"), Path.Combine(folder, "morph.fbx"));
        var model = Cook(folder, "morph.fbx", """{ "keepOrigin": true, "targetLength": 1 }""");

        Assert.Equal(["tall", "wide"], model.Skeleton!.Morphs);
        var wide = Assert.Single(model.Morphs!.Deltas, delta => delta.Target == 1);
        AssertNear(new Vector3(1f, 0f, 0f), model.Vertices[wide.Vertex].Position);
        AssertNear(new Vector3(0.5f, 0f, 0f), wide.Position);
        var tall = Assert.Single(model.Morphs.Deltas, delta => delta.Target == 0);
        AssertNear(new Vector3(0f, 1f, 0f), model.Vertices[tall.Vertex].Position);
        AssertNear(new Vector3(0f, 2f, 0f), tall.Position);

        var weights = new float[2];
        var clip = Assert.Single(model.Clips);
        clip.SampleMorphs(0.5f, weights);
        Assert.Equal(0.8f, weights[0], 3);
        clip.SampleMorphs(0f, weights);
        Assert.Equal(0f, weights[0], 3);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_example_face_blinks_in_its_clip_and_keeps_one_target_for_each_name()
    {
        string folder = Temp();
        File.Copy(InRepository("examples", "Faces", "content", "face.glb"), Path.Combine(folder, "face.glb"));
        var model = Cook(folder, "face.glb", """{ "keepOrigin": true }""");

        // The smile is in the head's, the lips', the mouth's and the brows' meshes.
        // They go by name, whatever order the file has them in, so every machine cooks the same bytes.
        Assert.Equal(["blink", "frown", "open", "smile"], model.Skeleton!.Morphs);
        Assert.Equal(model.Skeleton.Morphs, model.Morphs!.Names);

        // The idle blinks between 1 and 1.1 seconds, and leaves the rest of the face alone.
        var idle = Assert.Single(model.Clips, clip => clip.Name == "idle");
        var weights = new float[4];
        idle.SampleMorphs(1.05f, weights);
        Assert.Equal([1f, float.NaN, float.NaN, float.NaN], weights);
        idle.SampleMorphs(0.5f, weights);
        Assert.Equal(0f, weights[0]);

        // The lips and the mouth both open as they talk: their one weight isn't added up twice.
        var talk = Assert.Single(model.Clips, clip => clip.Name == "talk");
        talk.SampleMorphs(0.125f + 1f, weights);
        Assert.InRange(weights[2], 0.7f, 0.8f);

        // A blink brings the lids' lower edge down over the eyes, to about y -0.05.
        float lowest = model.Morphs.Deltas.Where(delta => delta.Target == 0).Min(delta => model.Vertices[delta.Vertex].Position.Y + delta.Position.Y);
        Assert.InRange(lowest, -0.07f, -0.03f);
    }

    private static string InRepository(params string[] path) => Path.Combine([AppContext.BaseDirectory, "..", "..", "..", "..", "..", .. path]);

    private static void AssertNear(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < 1e-4f, $"Expected {expected}, not {actual}.");

    private static ModelData Cook(string folder, string name, string sidecar)
    {
        File.WriteAllText(Path.Combine(folder, name + ".cook.json"), sidecar);
        var store = new MemoryStore();
        var result = new CookPipeline(ModelCookers.All, new CookOptions(CacheFolder: null) { CacheLimit = CacheSize.Default }).Cook([new FolderRoot(folder)], store);
        Assert.True(result.Succeeded, string.Join("\n", result.Problems));
        return ModelFile.Read(new MemoryStream(ModelCookers.StandAlone(store, store.Manifest.Assets[name].Hash, name)), name);
    }

    private static void WriteTriangle(string folder)
    {
        var gltf = new GltfBuilder();
        int position = gltf.Accessor(GltfBuilder.Floats([0f, 0f, 0f, 1f, 0f, 0f, 0f, 1f, 0f]), 5126, 3, "VEC3", min: [0f, 0f, 0f], max: [1f, 1f, 0f]);
        int bump = gltf.Accessor(GltfBuilder.Floats([0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 0f]), 5126, 3, "VEC3", min: [0f, 0f, 0f], max: [1f, 0f, 0f]);
        int still = gltf.Accessor(GltfBuilder.Floats([0f, 0f, 0f, 0f, 0f, 0f, 1e-6f, 0f, 0f]), 5126, 3, "VEC3", min: [0f, 0f, 0f], max: [1e-6f, 0f, 0f]);
        float half = MathF.Sqrt(0.5f);
        gltf.Write(Path.Combine(folder, "bump.gltf"), new JsonObject
        {
            ["nodes"] = new JsonArray(new JsonObject
            {
                ["name"] = "sign",
                ["mesh"] = 0,
                ["rotation"] = new JsonArray(0f, half, 0f, half),
                ["scale"] = new JsonArray(2f, 2f, 2f),
            }),
            ["meshes"] = new JsonArray(new JsonObject
            {
                ["primitives"] = new JsonArray(new JsonObject
                {
                    ["attributes"] = new JsonObject { ["POSITION"] = position },
                    ["targets"] = new JsonArray(new JsonObject { ["POSITION"] = bump }, new JsonObject { ["POSITION"] = still }),
                    ["material"] = 0,
                }),
                ["extras"] = new JsonObject { ["targetNames"] = new JsonArray("bump", "still") },
            }),
            ["materials"] = new JsonArray(new JsonObject { ["name"] = "tin" }),
        });
    }
}
