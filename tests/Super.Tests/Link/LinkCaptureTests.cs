using System.Numerics;
using System.Text.Json.Nodes;
using Super.Testing;
using Super.Tests.SceneFiles;

namespace Super.Tests.Link;

[SceneComponent]
internal record struct Chases(Entity Prey, Entity? Friend = null, float Speed = 3f);

[SceneComponent]
internal readonly record struct Slope([property: System.ComponentModel.DataAnnotations.Range(0, 1)] float Steep);

[SceneComponent]
internal record struct Locked(int Turns = 1)
{
    private int _tries;

    public readonly int Tries => _tries;

    public void Try() => _tries++;
}

[Collection(LinkCollection.Name)]
[Trait("Speed", "Slow")]
public class LinkCaptureTests
{
    private const string Yard = """
        {
          "entities": {
            "big door": {
              "transform": { "position": [1, 2, 3], "rotation": [0, 90, 0], "scale": 2 },
              "tag": "door",
              "children": { "handle": { "transform": {}, "model": "models/handle.glb", "opens": "big door" } }
            },
            "lamp": { "scene": "props/lamp" }
          }
        }
        """;

    private const string Lamp = """{ "entities": { "post": { "transform": {}, "children": { "flame": { "transform": {}, "tag": "flame" } } } } }""";

    private const string Pair = """{ "entities": { "one": { "tag": "one" }, "two": { "tag": "two" } } }""";

    private static MemoryContent Files()
    {
        var files = new MemoryContent { ["scenes/yard.json"] = Yard, ["scenes/props/lamp.json"] = Lamp, ["scenes/props/pair.json"] = Pair };
        files.AddModel("models/handle.glb");
        return files;
    }

    /// <summary>What a program gets for a capture: what's left out, and the scene.</summary>
    private static (List<string> LeftOut, string Scene) Capture(LinkStage stage)
    {
        using var program = stage.Call();
        program.Until("playing");
        program.Send("capture");
        var told = program.Until("ok", "refused");
        Assert.Equal("ok 1", told[^1]);
        Assert.StartsWith("scene ", told[^2]);
        return (told[..^2], told[^2]["scene ".Length..]);
    }

    private static JsonObject Entities(string scene) => JsonNode.Parse(scene)!["entities"]!.AsObject();

    private static void Same(string expected, JsonNode? actual) =>
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), actual), $"Expected {expected}, got {actual?.ToJsonString()}");

    [Fact]
    public void Writes_a_scene_as_it_has_become_under_the_names_of_its_file()
    {
        using var stage = new LinkStage(Files());
        stage.Scenes.Go("yard");
        stage.Frame();
        var scene = stage.Scenes.Current!;
        stage.World.Get<Transform>(scene.Find("big door")!.Value).Position = new Vector3(5f, 0f, 0f);
        stage.World.Destroy(scene.Find("lamp/flame")!.Value);
        scene.Spawn("props/lamp", Transform.At(Vector3.UnitX));
        scene.Spawn("props/pair");

        var (leftOut, text) = Capture(stage);

        Assert.Empty(leftOut);
        Same("""
            {
              "big door": {
                "transform": { "position": [5, 0, 0], "rotation": [0, 90, 0], "scale": 2 },
                "tag": { "value": "door" },
                "children": { "handle": { "transform": {}, "model": { "value": "models/handle.glb" }, "opens": { "value": "big door" } } }
              },
              "lamp": { "transform": {} },
              "post": { "transform": { "position": [1, 0, 0] }, "children": { "flame": { "transform": {}, "tag": { "value": "flame" } } } },
              "pair": { "transform": {}, "children": { "one": { "tag": { "value": "one" } }, "two": { "tag": { "value": "two" } } } }
            }
            """, Entities(text));
    }

    [Fact]
    public void Gives_what_it_wrote_back_when_that_is_opened()
    {
        var files = Files();
        using var stage = new LinkStage(files);
        var prey = stage.World.Spawn(Transform.At(new Vector3(1f, 2f, 3f)), new Tag("prey"));
        var camera = new Camera(Vector3.One, Vector3.Zero, 1f) { Shift = new Vector2(0.25f, 0f), WideAs = 2f };
        stage.World.Spawn(new Chases(prey, prey, 5f), camera, new Tag("wolf"));

        var (leftOut, text) = Capture(stage);
        files["scenes/again.json"] = text;
        using var again = new SceneStage(files);
        again.Open("again");

        Assert.Empty(leftOut);
        Assert.Equal(new Vector3(1f, 2f, 3f), again.World.Get<Transform>(again["prey"]).Position);
        Assert.Equal(new Chases(again["prey"], again["prey"], 5f), again.World.Get<Chases>(again["wolf"]));
        var seen = again.World.Get<Camera>(again["wolf"]);
        Assert.Equal(1f, seen.FieldOfView, 1e-4f);
        Assert.Equal(camera, seen with { FieldOfView = 1f });
    }

    [Fact]
    public void Calls_what_code_spawned_after_its_model_or_what_it_has()
    {
        using var stage = new LinkStage(Files());
        stage.Scenes.Go("yard");
        stage.Frame();
        var handle = new Model(stage.Host.Content.Model("models/handle.glb"));
        stage.World.Spawn(Transform.Identity, handle);
        stage.World.Spawn(Transform.Identity, handle, new Tag("second"));
        stage.World.Spawn(new Static(), new Tag("lamp"));
        stage.World.Spawn(Transform.Identity);
        stage.World.Spawn(new Hidden());

        var entities = Entities(Capture(stage).Scene);

        Assert.Equal(["big door", "lamp", "handle", "handle 2", "tag", "entity", "hidden"], entities.Select(entity => entity.Key));
        Assert.Equal("second", (string?)entities["handle 2"]!["tag"]!["value"]);
    }

    [Fact]
    public void Says_what_no_file_can_hold_and_writes_the_rest()
    {
        using var stage = new LinkStage(Files());
        var world = stage.World;
        var top = world.Spawn(Transform.Identity, new Fuse(3f));
        var gone = world.Spawn(Transform.Identity);
        var locked = new Locked(4);
        locked.Try();
        Assert.Equal(1, locked.Tries);
        var made = stage.Host.Content.Texture(new GeneratedTexture(1, 1, new byte[4]));
        var glass = stage.Host.Content.Model("models/handle.glb");
        world.Spawn(new Lantern(glass, 2f, made, new Quaternion(1f, 0f, 0f, 0f)), locked);
        world.Spawn(new Model(ModelRef.Sphere), new Slope(7f), new Parent(top, "hand"));
        world.Spawn(new Chases(gone));
        world.Spawn(new Chases(top, gone));
        world.Spawn(new Fuse(1f), new Health(1));
        world.Destroy(gone);

        var (leftOut, text) = Capture(stage);

        string[] expected =
        [
            "left-out chases 1 \"needs prey, which names an entity that's gone\"",
            "left-out chases.friend 1 \"names an entity that's gone\"",
            "left-out fuse 2 \"is not a component scene files can write. Mark the struct Fuse with [SceneComponent] first\"",
            // Another test's component has that name in files.
            "left-out health 1 \"is Super.Tests.Link.Health, and a scene file means Super.Tests.SceneFiles.SceneComponentTests+Health by that name\"",
            "left-out lantern.soot 1 \"was made in code, and a file can only name what was cooked\"",
            "left-out lantern.swing 1 \"can't be written in a scene file\"",
            "left-out locked.tries 1 \"can't be written in a scene file\"",
            "left-out model 1 \"needs value, which was made in code, and a file can only name what was cooked\"",
            "left-out parent.bone 1 \"can't be written in a scene file\"",
            "left-out slope 1 \"slope.steep must be from 0 to 1\"",
        ];
        Assert.Equal(expected, leftOut);
        Same("""
            {
              "fuse": { "transform": {}, "children": { "slope": { "transform": {} } } },
              "chases 2": { "chases": { "prey": "fuse" } },
              "lantern": { "lantern": { "glass": "models/handle.glb", "oil": 2 }, "locked": { "turns": 4 } }
            }
            """, Entities(text));
    }

    [Fact]
    public void Refuses_a_world_that_is_too_deep_for_a_file()
    {
        using var stage = new LinkStage();
        var above = stage.World.Spawn(Transform.Identity);
        for (int i = 0; i < 60; i++)
        {
            above = stage.World.Spawn(Transform.Identity, new Parent(above));
        }

        using var program = stage.Call();
        program.Send("capture");

        Assert.Contains("this is not valid JSON", program.Until("ok", "refused")[^1]);
        program.Send("pause");
        program.Until("ok 2");
    }
}
