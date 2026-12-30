using Super.Testing;

namespace Super.Tests.SceneFiles;

public class SceneMistakeTests
{
    [Fact]
    public void A_scene_file_that_still_ends_in_json_says_what_to_call_it()
    {
        const string rename = "scenes/hall.json has to be called scenes/hall.scene, as scene files end in .scene.";
        var files = new MemoryContent
        {
            ["scenes/hall.json"] = """{ "entities": {} }""",
            ["scenes/room.scene"] = """{ "entities": { "way": { "scene": "hall" } } }""",
        };

        Assert.Equal([rename], SceneStage.Mistakes(files, "hall"));
        Assert.Contains(rename, Assert.Single(SceneStage.Mistakes(files)));
    }

    private const string Post = """{ "entities": { "post": { "children": { "top": { "pointLight": { "color": [1, 1, 1], "range": 4 } } } } } }""";

    [Theory]
    [InlineData("[]", "scenes/room.scene:1: this file must be an object")]
    [InlineData("{}", "scenes/room.scene:1: entities is missing")]
    [InlineData("""{ "entities": [] }""", "scenes/room.scene:1: entities must be an object, with each entity under its name")]
    [InlineData("""{ "entities": {}, "name": "x" }""", "scenes/room.scene:1: name is not a field of a scene. Its entities go under entities")]
    [InlineData("""{ "entities": {}, "entities": {} }""", "scenes/room.scene:1: entities is there twice")]
    [InlineData("""{ "$schema": "a", "$schema": "b", "entities": {} }""", "scenes/room.scene:1: $schema is there twice")]
    [InlineData("{ \"entities\": {\n \"\\ud800\": {} } }", "scenes/room.scene:2: this text can't be read. It has half of a letter that is written as two \\u escapes")]
    [InlineData("""{ "\ud800": 1, "entities": {} }""", "scenes/room.scene:1: this text can't be read. It has half of a letter that is written as two \\u escapes")]
    [InlineData("""{ "entities": { "a": { "": {} } } }""", "scenes/room.scene:1: a has a component with no name")]
    [InlineData("""{ "entities": { "a": { "/transform": {} } } }""", "scenes/room.scene:1: a has the key \"/transform\", which has a name missing. A change to a placed scene is an entity's path, a / and a component")]
    [InlineData("""{ "entities": { "a": { "flame/": {} } } }""", "scenes/room.scene:1: a has the key \"flame/\", which has a name missing. A change to a placed scene is an entity's path, a / and a component")]
    [InlineData("""{ "entities": { "": {} } }""", "scenes/room.scene:1: an entity needs a name")]
    [InlineData("""{ "entities": { "a/b": {} } }""", "scenes/room.scene:1: a/b can't be an entity's name, because paths have a / between names")]
    [InlineData("{ \"entities\": { \"a\": {},\n\"a\": {} } }", "scenes/room.scene:2: a is there twice")]
    public void A_file_that_isnt_a_scene_says_why(string text, string expected) =>
        Assert.Equal([expected], SceneStage.Mistakes(new MemoryContent { ["scenes/room.scene"] = text }));

    [Theory]
    [InlineData("{ \"entities\": {\n \"a\": {} \n \"b\": {} } }", "scenes/room.scene:3: this is not valid JSON: '\"' is invalid after a value. Expected either ',', '}', or ']'")]
    [InlineData("{ \"entities\": {} }\n{}", "scenes/room.scene:2: this is not valid JSON: '{' is invalid after a single JSON value. Expected end of data")]
    public void A_file_that_isnt_JSON_says_where(string text, string expected)
    {
        // Read as it is, since cooking stops such a file before a game sees it.
        var problems = new List<string>();
        _ = new SceneFile("scenes/room.scene", System.Text.Encoding.UTF8.GetBytes(text), problems);

        Assert.Equal([expected], problems);
    }

    [Theory]
    [InlineData("3", "thing must be an object, with its components in it")]
    [InlineData("""{ "children": 3 }""", "thing children must be an object, with each entity under its name")]
    [InlineData("""{ "children": { "a": {}, "a": {} } }""", "thing/a is there twice")]
    [InlineData("""{ "tag": "a", "tag": "b" }""", "thing has tag twice")]
    [InlineData("""{ "scene": {} }""", "thing scene must be text, the name of a scene to place")]
    [InlineData("""{ "lihgt": {} }""", "thing lihgt is not a component scene files can write")]
    [InlineData("""{ "opens-tag": "thing" }""", "thing opens-tag is not a component scene files can write")]
    [InlineData("""{ "point-light": {} }""", "thing point-light is not a component. The name is pointLight")]
    [InlineData("""{ "unmarked": {} }""", "thing unmarked is not a component scene files can write. Mark the struct " + nameof(Unmarked) + " with [SceneComponent] first")]
    [InlineData("""{ "transform": { "postion": [1, 2, 3] } }""", "thing transform.postion is not a field of Transform")]
    [InlineData("""{ "transform": { "scale": "big" } }""", "thing transform.scale must be a number or a list of three numbers, such as [1, 0, 2]")]
    [InlineData("""{ "transform": { "scale": [1, 2] } }""", "thing transform.scale must be a list of three numbers, such as [1, 0, 2]")]
    [InlineData("""{ "transform": 3 }""", "thing transform must be an object")]
    [InlineData("""{ "camera": { "position": [0, 0, 0], "target": [0, 0, 1], "shift": [1] } }""", "thing camera.shift must be a list of two numbers, such as [1, 2]")]
    [InlineData("""{ "pointLight": { "range": 3 } }""", "thing pointLight.color is missing")]
    [InlineData("""{ "pointLight": { "range": 3, "range": 4, "color": [1, 1, 1] } }""", "thing pointLight.range is there twice")]
    [InlineData("""{ "model": "models/gone.glb" }""", "thing model models/gone.glb isn't in the cooked content. Check the name, including its case and extension.")]
    [InlineData("""{ "sound": { "clip": "audio/gone.wav" } }""", "thing sound.clip audio/gone.wav isn't in the cooked content. Check the name, including its case and extension.")]
    [InlineData("""{ "model": null }""", "thing model must be text")]
    [InlineData("""{ "power": 11 }""", "thing power must be from 0 to 10")]
    [InlineData("""{ "power": { "value": 3, "of": "ice" } }""", "thing power.of must be one of fire, water")]
    [InlineData("""{ "opens": "door" }""", "thing opens points at door, but the scene has no entity there")]
    [InlineData("""{ "opens": 3 }""", "thing opens must be text")]
    [InlineData("""{ "bent": { "by": { "keys": [{ "time": 1, "value": 0 }, { "time": 0, "value": 1 }] } } }""", "thing bent: Curve keys must be in order of time, but key 1 at 0 comes after 1.")]
    [InlineData("""{ "scene": "gone" }""", "thing scene scenes/gone.scene isn't in the cooked content. Check the name, including its case and extension.")]
    [InlineData("""{ "top/pointLight": {} }""", "thing top/pointLight would change top in a placed scene, but thing places none")]
    public void A_mistake_in_an_entity_names_it_and_its_line(string thing, string expected) =>
        Assert.Equal([$"scenes/room.scene:2: {expected}"], SceneStage.Mistakes(thing));

    [Theory]
    [InlineData("""{ "scene": "post", "tip/pointLight": { "range": 5 } }""", "thing tip/pointLight would change tip, but post has no entity there")]
    [InlineData("""{ "scene": "post", "top/pointLight": { "rang": 5 } }""", "thing top/pointLight.rang is not a field of PointLight")]
    [InlineData("""{ "scene": "post", "top/light": {} }""", "thing top/light is not a component scene files can write")]
    [InlineData("""{ "scene": "post", "pointLight": { "range": 5 } }""", "thing pointLight.color is missing")]
    [InlineData("""{ "scene": "post", "top/scene": "post" }""", "thing top/scene can't be changed from outside its scene. Only components can")]
    [InlineData("""{ "scene": "post", "top/children": {} }""", "thing top/children can't be changed from outside its scene. Only components can")]
    [InlineData("""{ "scene": "post", "children": { "top": {} } }""", "thing/top is already in post. To change it, write its path before the component, as in \"top/model\"")]
    [InlineData("""{ "scene": "post", "top/pointLight": { "falloff": {} }, "top/swim": { "amplitude": 1 } }""", "thing top/swim.bodyLength is missing")]
    [InlineData("""{ "scene": "post", "opens": "top" }""", "thing opens points at top, but the scene has no entity there")]
    public void A_mistake_in_what_changes_a_placed_scene_is_in_the_file_that_places_it(string thing, string expected)
    {
        var files = new MemoryContent { ["scenes/post.scene"] = Post, ["scenes/room.scene"] = $"{{ \"entities\": {{\n\"thing\": {thing}\n}} }}" };

        Assert.Equal([$"scenes/room.scene:2: {expected}"], SceneStage.Mistakes(files));
    }

    [Fact]
    public void What_a_change_leaves_missing_is_on_the_line_that_changes_it()
    {
        var files = new MemoryContent
        {
            ["scenes/post.scene"] = Post,
            ["scenes/room.scene"] = """
                {
                  "entities": {
                    "a": {
                      "scene": "post",
                      "top/model": {
                        "color": [1, 1, 1]
                      }
                    }
                  }
                }
                """,
        };

        Assert.Equal(["scenes/room.scene:5: a top/model.value is missing"], SceneStage.Mistakes(files));
    }

    [Fact]
    public void A_nested_value_that_is_still_missing_after_a_change_is_found()
    {
        // The model had no fade, and one needs both its ends.
        var files = new MemoryContent
        {
            ["scenes/post.scene"] = """{ "entities": { "post": { "model": "post.glb" } } }""",
            ["scenes/room.scene"] = """{ "entities": { "a": { "scene": "post", "model": { "fade": { "start": 3 } } } } }""",
        };
        files.AddModel("post.glb");

        Assert.Equal(["scenes/room.scene:1: a model.fade.end is missing"], SceneStage.Mistakes(files));
    }

    [Fact]
    public void A_scene_that_places_itself_says_so_once()
    {
        var files = new MemoryContent { ["scenes/room.scene"] = "{ \"entities\": {\n\"again\": { \"scene\": \"room\" } } }" };

        Assert.Equal(["scenes/room.scene:2: again scene places room inside itself (room > room), which would never end"], SceneStage.Mistakes(files));
    }

    [Fact]
    public void Scenes_that_place_each_other_are_named_in_turn()
    {
        var files = new MemoryContent
        {
            ["scenes/room.scene"] = """{ "entities": { "a": { "scene": "hall" } } }""",
            ["scenes/hall.scene"] = """{ "entities": { "b": { "scene": "yard" } } }""",
            ["scenes/yard.scene"] = """{ "entities": { "c": { "children": { "d": { "scene": "hall" } } } } }""",
        };

        Assert.Equal(["scenes/yard.scene:1: c/d scene places hall inside itself (hall > yard > hall), which would never end"], SceneStage.Mistakes(files));
    }

    [Fact]
    public void A_mistake_in_a_placed_scene_is_said_once_and_blames_nothing_that_depends_on_it()
    {
        var files = new MemoryContent
        {
            ["scenes/post.scene"] = """{ "entities": { "post": { "tag": 3, "childern": {} } } }""",
            ["scenes/room.scene"] = """
                { "entities": {
                    "a": { "scene": "post", "tag": "a", "top/tag": "b", "opens": "a/top" },
                    "b": { "scene": "post" }
                } }
                """,
        };

        Assert.Equal(
            ["scenes/post.scene:1: post tag must be text", "scenes/post.scene:1: post childern is not a component scene files can write"],
            SceneStage.Mistakes(files));
    }

    [Theory]
    [InlineData("3", "a scene must be text, the name of a scene to place")]
    [InlineData("\"gone\"", "a scene scenes/gone.scene isn't in the cooked content. Check the name, including its case and extension.")]
    public void A_scene_that_cant_be_placed_is_the_only_mistake(string scene, string expected)
    {
        var files = new MemoryContent
        {
            ["scenes/room.scene"] = $$"""{ "entities": { "a": { "scene": {{scene}}, "pointLight": { "range": 3 }, "top/pointLight": { "range": 3 }, "opens": "a/top" } } }""",
        };

        Assert.Equal([$"scenes/room.scene:1: {expected}"], SceneStage.Mistakes(files));
    }

    [Fact]
    public void Every_mistake_is_found_at_once()
    {
        var files = new MemoryContent
        {
            ["scenes/room.scene"] = """
                {
                  "entities": {
                    "a": {
                      "tag": 3,
                      "transform": {
                        "position": [1, 2],
                        "roll": 4,
                      },
                    },
                    "b": { "opens": "c" },
                  },
                }
                """,
        };

        Assert.Equal(
            [
                "scenes/room.scene:4: a tag must be text",
                "scenes/room.scene:6: a transform.position must be a list of three numbers, such as [1, 0, 2]",
                "scenes/room.scene:7: a transform.roll is not a field of Transform",
                "scenes/room.scene:10: b opens points at c, but the scene has no entity there",
            ],
            SceneStage.Mistakes(files));
    }

    private enum Element
    {
        Fire,
        Water,
    }

    [SceneComponent]
    private record struct Power([System.ComponentModel.DataAnnotations.Range(0, 10)] int Value, Element Of = Element.Fire);

    [SceneComponent]
    private record struct Bent(Curve By);

    private record struct Unmarked(int Value);

    [Fact]
    public void A_wrong_path_in_a_placed_scene_is_said_once_and_stops_nothing_else()
    {
        // The path is shorter than the name of the entity at the top of its scene, which is cut off the front of paths.
        var files = new MemoryContent
        {
            ["scenes/gate.scene"] = """{ "entities": { "lever": { "opens": "x" } } }""",
            ["scenes/room.scene"] = """{ "entities": { "a": { "scene": "gate" } } }""",
        };

        var problems = SceneStage.Mistakes(files);

        Assert.Contains(problems, problem => problem.StartsWith("scenes/gate.scene:1: lever opens", StringComparison.Ordinal));
        Assert.All(problems, problem => Assert.StartsWith("scenes/", problem));
    }

    [Theory]
    [InlineData("{ \"tag\":\n\"\\ud800\" }")]
    [InlineData("{ \"tag\": {\n\"\\ud800\": 1 } }")]
    [InlineData("{ \"tag\": [1,\n\"\\ud800\"] }")]
    public void Half_a_letter_inside_a_component_is_said_with_its_line(string thing) =>
        Assert.Equal(
            ["scenes/room.scene:3: this text can't be read. It has half of a letter that is written as two \\u escapes"],
            SceneStage.Mistakes(thing));

    [Fact]
    public void A_file_that_isnt_UTF8_says_so()
    {
        // Read as it is, since a game's files are text by the time a game sees them.
        byte[] text = [.. "{ \"entities\": {\n\"caf"u8, 0xE9, .. "\": {} } }"u8];
        var problems = new List<string>();
        _ = new SceneFile("scenes/room.scene", text, problems);

        Assert.Equal(["scenes/room.scene:2: this file is not UTF-8 text. Save it as UTF-8"], problems);
    }
}
