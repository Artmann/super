using System.Numerics;
using Super.Testing;

namespace Super.Tests.SceneFiles;

public class ScenePlacingTests
{
    /// <summary>A scene with one entity at its top, so what places it changes that one.</summary>
    private const string Torch = """
        {
          "entities": {
            "torch": {
              "tag": "torch",
              "transform": { "position": [0, 1, 0], "rotation": [0, 90, 0], "scale": 0.5 },
              "children": {
                "flame": {
                  "tag": "flame",
                  "transform": { "position": [0, 2, 0] },
                  "pointLight": { "color": [1, 0.6, 0.2], "range": 6, "radius": 0.1, "falloff": { "fadeStart": 0.5, "curve": 2 } },
                },
              },
            },
          },
        }
        """;

    /// <summary>A scene with two, so what places it is an entity of its own that holds them.</summary>
    private const string Pair = """
        { "entities": { "left": { "tag": "left", "transform": { "position": [-1, 0, 0] } }, "right": { "tag": "right", "opens": "left" } } }
        """;

    private static MemoryContent Room(string entities) => new()
    {
        ["scenes/props/torch.scene"] = Torch,
        ["scenes/pair.scene"] = Pair,
        ["scenes/room.scene"] = $"{{ \"entities\": {{\n{entities}\n}} }}",
    };

    [Fact]
    public void What_is_written_beside_a_placed_scene_changes_only_those_values_of_its_top_entity()
    {
        using var stage = new SceneStage(Room(""" "wall-torch": { "scene": "props/torch", "transform": { "position": [5, 0, 0] } } """));
        stage.Open("room");

        var torch = stage.World.Get<Transform>(stage["torch"]);
        Assert.Equal(new Vector3(5f, 0f, 0f), torch.Position);
        Assert.Equal(Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f), torch.Rotation);
        Assert.Equal(new Vector3(0.5f), torch.Scale);
        Assert.False(stage.World.Has<Parent>(stage["torch"]));
        Assert.Equal(new Vector3(5f, 1f, 0f), stage.PlaceOf(stage["flame"]));
    }

    [Fact]
    public void A_path_before_the_component_changes_an_entity_inside()
    {
        using var stage = new SceneStage(Room(
            """ "a": { "scene": "props/torch", "flame/pointLight": { "range": 9, "falloff": { "curve": 3 } }, "flame/hidden": {} } """));
        stage.Open("room");

        var light = stage.World.Get<PointLight>(stage["flame"]);
        Assert.Equal(new PointLight(default, new Vector3(1f, 0.6f, 0.2f), 9f) { Radius = 0.1f, Falloff = new Rendition.LightFalloff(0.5f, 3f) }, light);
        Assert.True(stage.World.Has<Hidden>(stage["flame"]));
        Assert.False(stage.World.Has<Hidden>(stage["torch"]));
    }

    [Fact]
    public void Each_copy_has_its_own_changes()
    {
        using var stage = new SceneStage(Room("""
            "a": { "scene": "props/torch", "flame/pointLight": { "range": 9 } },
            "b": { "scene": "props/torch" },
            "c": { "scene": "props/torch", "tag": "special" }
            """));
        stage.Open("room");

        Assert.Equal([6f, 6f, 9f], stage.All("flame").Select(flame => stage.World.Get<PointLight>(flame).Range).Order());
        Assert.Equal(2, stage.All("torch").Count);
        Assert.Single(stage.All("special"));
    }

    [Fact]
    public void A_scene_with_several_top_entities_goes_under_the_one_that_places_it()
    {
        using var stage = new SceneStage(Room(""" "here": { "scene": "pair", "tag": "here", "transform": { "position": [0, 0, 4] } } """));
        stage.Open("room");

        Assert.Equal(stage["here"], stage.World.Get<Parent>(stage["left"]).Value);
        Assert.Equal(stage["here"], stage.World.Get<Parent>(stage["right"]).Value);
        Assert.Equal(new Vector3(-1f, 0f, 4f), stage.PlaceOf(stage["left"]));
    }

    [Fact]
    public void Entity_paths_stay_right_in_a_placed_scene_and_reach_into_one()
    {
        using var stage = new SceneStage(Room("""
            "first": { "scene": "pair", "tag": "first" },
            "second": { "scene": "pair", "tag": "second" },
            "lever": { "tag": "lever", "opens": "second/left" }
            """));
        stage.Open("room");

        var left = stage.World.Get<Opens>(stage["lever"]).Value;
        Assert.Equal(stage["second"], stage.World.Get<Parent>(left).Value);
        Assert.All(stage.All("right"), right =>
            Assert.Equal(stage.World.Get<Parent>(right).Value, stage.World.Get<Parent>(stage.World.Get<Opens>(right).Value).Value));
    }

    [Fact]
    public void Entity_paths_follow_a_top_entity_that_got_another_name()
    {
        using var stage = new SceneStage(new MemoryContent
        {
            ["scenes/gate.scene"] = """
                { "entities": { "gate": { "tag": "gate", "children": { "lock": { "tag": "lock", "opens": "gate" }, "key": { "tag": "key", "opens": "gate/lock" } } } } }
                """,
            ["scenes/yard.scene"] = """{ "entities": { "north": { "scene": "gate" }, "post": { "tag": "post" } } }""",
            ["scenes/room.scene"] = """{ "entities": { "yard": { "scene": "yard", "north/key/opens": "yard/post" }, "gate": { "tag": "other" } } }""",
        });
        stage.Open("room");

        Assert.Equal(stage["gate"], stage.World.Get<Opens>(stage["lock"]).Value);
        Assert.Equal(stage["post"], stage.World.Get<Opens>(stage["key"]).Value);
    }

    [Fact]
    public void A_placed_scene_can_have_more_children()
    {
        using var stage = new SceneStage(Room(""" "a": { "scene": "props/torch", "children": { "moth": { "tag": "moth" } } } """));
        stage.Open("room");

        Assert.Equal(stage["torch"], stage.World.Get<Parent>(stage["moth"]).Value);
        Assert.Equal(stage["torch"], stage.World.Get<Parent>(stage["flame"]).Value);
    }

    [Fact]
    public void Scenes_are_placed_in_scenes_that_are_placed()
    {
        var files = Room(""" "hall": { "scene": "hall", "transform": { "position": [100, 0, 0] }, "torch/flame/pointLight": { "range": 3 } } """);
        files["scenes/hall.scene"] = """
            {
              "entities": {
                "hall": {
                  "transform": {},
                  "children": { "torch": { "scene": "props/torch", "transform": { "position": [10, 0, 0] }, "flame/pointLight": { "radius": 0.2 } } },
                },
              },
            }
            """;
        using var stage = new SceneStage(files);
        stage.Open("room");

        Assert.Equal(new Vector3(110f, 1f, 0f), stage.PlaceOf(stage["flame"]));
        var light = stage.World.Get<PointLight>(stage["flame"]);
        Assert.Equal((3f, 0.2f), (light.Range, light.Radius));
    }

    [Fact]
    public void A_change_can_add_a_component_and_replaces_a_list_or_a_curve_whole()
    {
        using var stage = new SceneStage(new MemoryContent
        {
            ["scenes/bell.scene"] = """
                { "entities": { "bell": { "swings": { "curve": { "keys": [{ "time": 0, "value": 0 }, { "time": 1, "value": 1 }] }, "notes": [1, 2, 3] } } } }
                """,
            ["scenes/room.scene"] = """
                { "entities": { "bell": { "scene": "bell", "tag": "bell", "swings": { "curve": { "easing": "linear" }, "notes": [4] } } } }
                """,
        });
        stage.Open("room");

        var swings = stage.World.Get<Swings>(stage["bell"]);
        Assert.Equal(Easing.Linear, swings.Curve.Easing);
        Assert.Equal([4], swings.Notes);
    }

    [SceneComponent]
    private record struct Swings(Curve Curve, int[] Notes);

    [Fact]
    public void Code_places_a_file_where_it_says_and_gets_the_top_entity()
    {
        using var stage = new SceneStage(Room(""));
        Entity placed = default;
        stage.Open(scene =>
        {
            scene.Spawn(new Tag("floor"));
            placed = scene.Spawn("props/torch", Transform.At(new Vector3(3f, 0f, 0f)));
        });

        Assert.Equal(stage["torch"], placed);
        Assert.Single(stage.All("floor"));
        // The file's own height and size count from there.
        Assert.Equal(new Vector3(3f, 1f, 0f), stage.World.Get<Transform>(placed).Position);
        Assert.Equal(new Vector3(0.5f), stage.World.Get<Transform>(placed).Scale);

        stage.Open(_ => { });
        Assert.False(stage.World.IsAlive(placed));
    }

    [Fact]
    public void A_file_placed_by_code_lands_where_it_would_as_a_child_there()
    {
        using var stage = new SceneStage(Room(""));
        var at = new Transform(new Vector3(3f, 2f, 1f), Quaternion.CreateFromYawPitchRoll(0.4f, 0.2f, 0.1f), new Vector3(2f));
        // A point beside the flame, so that how it's turned counts too.
        Vector3 Beside() => Vector3.Transform(Vector3.UnitX, WorldFrame.WorldMatrix(stage.World, stage["flame"], 1f));
        stage.Open(scene =>
        {
            var there = scene.Spawn(at);
            scene.World.Add(scene.Spawn("props/torch"), new Parent(there));
        });
        var child = Beside();
        stage.Open(scene => scene.Spawn("props/torch", at));
        var placed = Beside();

        Assert.True(Vector3.Distance(child, placed) < 1e-4f, $"As a child it's at {child}, but placed there it's at {placed}.");
    }

    [Fact]
    public void Code_that_places_a_file_with_several_top_entities_gets_one_that_holds_them()
    {
        using var stage = new SceneStage(Room(""));
        Entity pair = default;
        stage.Open(scene => pair = scene.Spawn("pair", Transform.At(new Vector3(0f, 0f, 9f))));

        Assert.Equal(pair, stage.World.Get<Parent>(stage["left"]).Value);
        Assert.Equal(new Vector3(-1f, 0f, 9f), stage.PlaceOf(stage["left"]));
        stage.World.Destroy(pair);
        Assert.Empty(stage.All("right"));
    }

    [Fact]
    public void Code_can_place_a_file_during_play_and_in_a_query()
    {
        using var stage = new SceneStage(Room(""));
        stage.Open(scene => scene.Spawn(new Tag("floor")));
        Entity torch = default;

        foreach (var row in stage.World.Query<Tag>())
        {
            torch = stage.Run.Scenes.Current!.Spawn("props/torch");
        }

        Assert.Equal(stage["torch"], torch);
        Assert.Equal(torch, stage.World.Get<Parent>(stage["flame"]).Value);
    }
}
