using System.Numerics;
using Super.Testing;

namespace Super.Tests.SceneFiles;

/// <summary>The shapes every game has, named in a scene file and to <c>content.Model</c>.</summary>
public class SceneBuiltInShapeTests
{
    private static MemoryContent Room(string entities) => new() { ["scenes/room.scene"] = $"{{ \"entities\": {entities} }}" };

    public static TheoryData<string, ModelRef> Shapes => new()
    {
        { "cube", ModelRef.Cube },
        { "sphere", ModelRef.Sphere },
        { "capsule", ModelRef.Capsule },
        { "cylinder", ModelRef.Cylinder },
        { "cone", ModelRef.Cone },
        { "plane", ModelRef.Plane },
        { "quad", ModelRef.Quad },
        { "torus", ModelRef.Torus },
    };

    [Theory]
    [MemberData(nameof(Shapes))]
    public void A_file_names_a_built_in_shape(string name, ModelRef shape)
    {
        using var stage = new SceneStage(Room($"{{ \"thing\": {{ \"tag\": \"thing\", \"transform\": {{}}, \"model\": \"{name}\" }} }}"));
        stage.Open("room");

        Assert.Equal(shape, stage.World.Get<Model>(stage["thing"]).Value);
    }

    [Fact]
    public void A_shape_in_a_file_takes_a_colour()
    {
        using var stage = new SceneStage(Room("""{ "door": { "tag": "door", "transform": {}, "model": { "value": "cube", "color": [0.2, 0.5, 0.8] } } }"""));
        stage.Open("room");

        var model = stage.World.Get<Model>(stage["door"]);
        Assert.Equal(ModelRef.Cube, model.Value);
        Assert.Equal(new Vector3(0.2f, 0.5f, 0.8f), model.Color);
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void Content_names_a_built_in_shape(string name, ModelRef shape)
    {
        using var stage = new SceneStage(Room("{}"));

        Assert.Equal(shape, stage.Content.Model(name));
    }

    [Fact]
    public void A_shape_is_named_in_lower_case_only()
    {
        Assert.Equal(
            ["scenes/room.scene:1: thing model Cube isn't in the cooked content. Check the name, including its case and extension. The built-in shapes are cube, sphere, capsule, cylinder, cone, plane, quad and torus."],
            SceneStage.Mistakes(Room("""{ "thing": { "transform": {}, "model": "Cube" } }""")));
    }

    [Fact]
    public void A_shape_has_no_rig_to_animate()
    {
        Assert.Equal(
            ["scenes/room.scene:1: knight animated.rig cube isn't in the cooked content. Check the name, including its case and extension."],
            SceneStage.Mistakes(Room("""{ "knight": { "animated": { "rig": "cube", "clip": "idle" } } }""")));
    }
}
