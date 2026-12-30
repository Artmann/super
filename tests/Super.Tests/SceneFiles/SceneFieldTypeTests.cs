using System.Numerics;
using System.Text.Json.Nodes;
using Super.Testing;

namespace Super.Tests.SceneFiles;

/// <summary>The field types a scene file writes its own way: a turn, a vector of four, a matrix and a surface.</summary>
public class SceneFieldTypeTests
{
    private const float Close = 1e-5f;

    private const string SmallSize = """{ "rules": [{ "match": "*.material.*", "material": { "size": 16 } }] }""";

    private const string Plain = """
        using Super.Materials;

        public sealed class Plain : MaterialGraph
        {
            public override Material Build() => new Material { Width = 2f };
        }
        """;

    [SceneComponent]
    private record struct Aimed(Quaternion Turn, Quaternion? Later = null);

    [SceneComponent]
    private record struct Tinted(Vector4 Tint);

    [SceneComponent]
    private record struct Hung(Matrix4x4 At);

    [SceneComponent]
    private record struct Clad(Surface Wall, Surface? Floor = null);

    private static SceneStage Stage(string component)
    {
        var files = new MemoryContent
        {
            ["cook.json"] = SmallSize,
            ["plain.material.cs"] = Plain,
            ["scenes/room.scene"] = $"{{ \"entities\": {{ \"thing\": {{ \"tag\": \"thing\", {component} }} }} }}",
        };
        var stage = new SceneStage(files);
        stage.Open("room");
        return stage;
    }

    private static T Read<T>(string component)
        where T : struct
    {
        using var stage = Stage(component);
        return stage.World.Get<T>(stage["thing"]);
    }

    /// <summary>What the schema says a component's field holds.</summary>
    private static JsonNode Field(string component, string field)
    {
        var content = new Content(new MemoryContent { ["scenes/none.scene"] = """{ "entities": {} }""" });
        content.Data.Scenes.Components.Game = typeof(SceneFieldTypeTests).Assembly;
        var written = JsonNode.Parse(SceneSchema.Text(content.Data.Scenes.Components, []))!["$defs"]!["components"]![component]!;
        return (written["anyOf"]?[1] ?? written)["properties"]![field]!;
    }

    private static void Same(Quaternion expected, Quaternion actual)
    {
        Assert.Equal(expected.X, actual.X, Close);
        Assert.Equal(expected.Y, actual.Y, Close);
        Assert.Equal(expected.Z, actual.Z, Close);
        Assert.Equal(expected.W, actual.W, Close);
    }

    [Fact]
    public void A_turn_is_degrees_round_x_y_and_z_as_a_transforms_is()
    {
        var aimed = Read<Aimed>(""" "aimed": { "turn": [0, 90, 0] } """);

        // A quarter turn round y: sine and cosine of 45 degrees.
        Same(new Quaternion(0f, 0.70710678f, 0f, 0.70710678f), aimed.Turn);
        Assert.Null(aimed.Later);
    }

    [Fact]
    public void A_turn_that_may_be_left_out_can_be_written_too()
    {
        var aimed = Read<Aimed>(""" "aimed": { "turn": [0, 0, 0], "later": [180, 0, 0] } """);

        Same(Quaternion.Identity, aimed.Turn);

        // Half a turn round x.
        Assert.Equal(1f, MathF.Abs(aimed.Later!.Value.X), Close);
        Assert.Equal(0f, aimed.Later.Value.W, Close);
    }

    [Fact]
    public void A_vector_of_four_is_four_numbers()
    {
        Assert.Equal(new Vector4(1f, 2f, 3f, 0.5f), Read<Tinted>(""" "tinted": { "tint": [1, 2, 3, 0.5] } """).Tint);
    }

    [Fact]
    public void A_vector_of_four_with_three_numbers_is_a_mistake()
    {
        var mistakes = SceneStage.Mistakes("""{ "tinted": { "tint": [1, 2, 3] } }""");

        Assert.Contains("A vector of four must be a list of four numbers.", Assert.Single(mistakes));
    }

    [Fact]
    public void A_matrix_is_written_as_a_transform()
    {
        var at = Read<Hung>(""" "hung": { "at": { "position": [1, 2, 3], "rotation": [0, 90, 0], "scale": 2 } } """).At;

        // Twice the size, a quarter turn round y, then moved: x points along -z and z along x.
        Assert.Equal(new Vector3(1f, 2f, 3f), at.Translation);
        var along = Vector3.TransformNormal(Vector3.UnitX, at);
        Assert.Equal(0f, along.X, Close);
        Assert.Equal(-2f, along.Z, Close);
        Assert.Equal(2f, Vector3.TransformNormal(Vector3.UnitY, at).Y, Close);
        Assert.Equal(Matrix4x4.Identity, Read<Hung>(""" "hung": { "at": {} } """).At);
    }

    [Fact]
    public void A_surface_is_the_name_of_a_cooked_material()
    {
        using var stage = Stage(""" "clad": { "wall": "plain.material.cs" } """);

        var clad = stage.World.Get<Clad>(stage["thing"]);

        Assert.Same(stage.Content.Surface("plain.material.cs"), clad.Wall);
        Assert.Equal(2f, clad.Wall.TileWidth);
        Assert.Null(clad.Floor);
    }

    [Fact]
    public void A_surface_that_is_not_a_name_is_a_mistake()
    {
        var mistakes = SceneStage.Mistakes("""{ "clad": { "wall": { "roughness": 1 } } }""");

        Assert.Contains("A surface must be the name of a material", Assert.Single(mistakes));
    }

    [Fact]
    public void The_schema_says_what_each_holds()
    {
        var turn = Field("aimed", "turn");
        Assert.Equal(("array", 3, 3, "°"), (turn["type"]!.GetValue<string>(), turn["minItems"]!.GetValue<int>(), turn["maxItems"]!.GetValue<int>(), turn["x-super"]!["unit"]!.GetValue<string>()));

        var tint = Field("tinted", "tint");
        Assert.Equal(("array", 4, 4), (tint["type"]!.GetValue<string>(), tint["minItems"]!.GetValue<int>(), tint["maxItems"]!.GetValue<int>()));

        var at = Field("hung", "at");
        Assert.Equal("object", at["type"]!.GetValue<string>());
        Assert.Equal(["position", "rotation", "scale"], at["properties"]!.AsObject().Select(part => part.Key));

        var wall = Field("clad", "wall");
        Assert.Equal(("string", "surface"), (wall["type"]!.GetValue<string>(), wall["x-super"]!["kind"]!.GetValue<string>()));

        // One that may be left out can also be null.
        Assert.Equal(["string", "null"], Field("clad", "floor")["type"]!.AsArray().Select(kind => kind!.GetValue<string>()));
    }
}
