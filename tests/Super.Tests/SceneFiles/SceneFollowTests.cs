using System.Numerics;
using Super.Testing;

namespace Super.Tests.SceneFiles;

/// <summary>An open scene found by the names in its file, and changed when the file is saved again.</summary>
public class SceneFollowTests
{
    private const string Torch = """
        { "entities": { "torch": { "tag": "torch", "transform": { "position": [0, 1, 0] }, "children": { "flame": { "tag": "flame" } } } } }
        """;

    private const string Pair = """
        { "entities": { "left": { "tag": "left" }, "right": { "tag": "right" } } }
        """;

    private static MemoryContent Room(string entities) => new()
    {
        ["scenes/props/torch.json"] = Torch,
        ["scenes/pair.json"] = Pair,
        ["scenes/room.json"] = Scene(entities),
    };

    private static string Scene(string entities) => $"{{ \"entities\": {{ {entities} }} }}";

    /// <summary>Saves a file again and plays the tick that takes it in.</summary>
    private static void Save(SceneStage stage, MemoryContent files, string path, string json)
    {
        files[path] = json;
        Assert.True(stage.Content.Data.Reload(new StringWriter()));
        stage.Run.Ticks(1);
    }

    [Fact]
    public void An_entity_is_found_by_its_path_in_the_file()
    {
        using var stage = new SceneStage(Room("""
            "door": { "tag": "door", "children": { "handle": { "tag": "handle" } } },
            "lamp": { "scene": "props/torch" }
            """));
        stage.Open("room");
        var scene = stage.Run.Scenes.Current!;

        Assert.Equal(stage["door"], scene.Find("door"));
        Assert.Equal(stage["handle"], scene.Find("door/handle"));
        Assert.Equal(stage["torch"], scene.Find("lamp"));
        Assert.Equal(stage["flame"], scene.Find("lamp/flame"));
        Assert.Null(scene.Find("door/knob"));
        Assert.Null(scene.Find(""));
    }

    [Fact]
    public void An_entity_the_game_destroyed_is_not_found()
    {
        using var stage = new SceneStage(Room("""
            "door": { "tag": "door" }
            """));
        stage.Open("room");
        stage.World.Destroy(stage["door"]);

        Assert.Null(stage.Run.Scenes.Current!.Find("door"));
    }

    [Fact]
    public void A_scene_built_in_code_finds_nothing_by_path_but_what_its_placed_copies_have()
    {
        using var stage = new SceneStage(Room(""));
        Entity torch = default;
        Entity pair = default;
        Entity plain = default;
        stage.Open(scene =>
        {
            torch = scene.Spawn("props/torch");
            pair = scene.Spawn("pair", Transform.At(new Vector3(0f, 0f, 9f)));
            plain = scene.Spawn(new Tag("plain"));
        });
        var scene = stage.Run.Scenes.Current!;

        Assert.Null(scene.Find("torch"));
        Assert.Equal(torch, scene.Find(torch, ""));
        Assert.Equal(stage["flame"], scene.Find(torch, "flame"));
        Assert.Equal(stage["left"], scene.Find(pair, "left"));
        Assert.Null(scene.Find(pair, ""));
        Assert.Null(scene.Find(plain, "flame"));
    }

    [Fact]
    public void A_saved_file_changes_only_the_components_it_changed()
    {
        var files = Room("""
            "enemy": { "tag": "enemy", "transform": { "position": [1, 0, 0] }, "pointLight": { "color": [1, 1, 1], "range": 3, "radius": 0.1, "falloff": { "fadeStart": 0.5, "curve": 2 } } }
            """);
        using var stage = new SceneStage(files);
        stage.Open("room");
        var enemy = stage["enemy"];
        // The enemy has walked since the scene was built.
        stage.World.Get<Transform>(enemy).Position = new Vector3(5f, 0f, 0f);

        Save(stage, files, "scenes/room.json", Scene("""
            "enemy": { "tag": "enemy", "transform": { "position": [1, 0, 0] }, "pointLight": { "color": [1, 1, 1], "range": 8, "radius": 0.1, "falloff": { "fadeStart": 0.5, "curve": 2 } } }
            """));

        Assert.Equal(enemy, stage["enemy"]);
        Assert.Equal(8f, stage.World.Get<PointLight>(enemy).Range);
        Assert.Equal(new Vector3(5f, 0f, 0f), stage.World.Get<Transform>(enemy).Position);
    }

    [Fact]
    public void A_saved_file_moves_an_entity_whose_transform_it_changed()
    {
        var files = Room("""
            "enemy": { "tag": "enemy", "transform": { "position": [1, 0, 0] } }
            """);
        using var stage = new SceneStage(files);
        stage.Open("room");
        stage.World.Get<Transform>(stage["enemy"]).Position = new Vector3(5f, 0f, 0f);

        Save(stage, files, "scenes/room.json", Scene("""
            "enemy": { "tag": "enemy", "transform": { "position": [2, 0, 0] } }
            """));

        Assert.Equal(new Vector3(2f, 0f, 0f), stage.World.Get<Transform>(stage["enemy"]).Position);
    }

    [Fact]
    public void A_saved_file_adds_and_takes_away_components_and_entities()
    {
        var files = Room("""
            "door": { "tag": "door", "pointLight": { "color": [1, 1, 1], "range": 3, "radius": 0.1, "falloff": { "fadeStart": 0.5, "curve": 2 } }, "children": { "handle": { "tag": "handle" } } },
            "crate": { "tag": "crate" }
            """);
        using var stage = new SceneStage(files);
        stage.Open("room");
        var door = stage["door"];

        Save(stage, files, "scenes/room.json", Scene("""
            "door": { "tag": "door", "hidden": {}, "children": { "knob": { "tag": "knob" } } },
            "barrel": { "tag": "barrel" }
            """));

        Assert.Equal(door, stage["door"]);
        Assert.False(stage.World.Has<PointLight>(door));
        Assert.True(stage.World.Has<Hidden>(door));
        Assert.Empty(stage.All("handle"));
        Assert.Empty(stage.All("crate"));
        Assert.Equal(door, stage.World.Get<Parent>(stage["knob"]).Value);
        Assert.Equal(stage["barrel"], stage.Run.Scenes.Current!.Find("barrel"));
    }

    [Fact]
    public void An_entity_the_game_destroyed_stays_gone_when_the_file_is_saved()
    {
        var files = Room("""
            "key": { "tag": "key" }, "door": { "tag": "door" }
            """);
        using var stage = new SceneStage(files);
        stage.Open("room");
        stage.World.Destroy(stage["key"]);

        Save(stage, files, "scenes/room.json", Scene("""
            "key": { "tag": "key" }, "door": { "tag": "gate" }
            """));

        Assert.Empty(stage.All("key"));
        Assert.Single(stage.All("gate"));
    }

    [Fact]
    public void A_component_that_names_an_entity_follows_the_file()
    {
        var files = Room("""
            "lever": { "tag": "lever", "opens": "door" }, "door": { "tag": "door" }, "gate": { "tag": "gate" }
            """);
        using var stage = new SceneStage(files);
        stage.Open("room");

        Save(stage, files, "scenes/room.json", Scene("""
            "lever": { "tag": "lever", "opens": "hatch" }, "door": { "tag": "door" }, "hatch": { "tag": "hatch" }
            """));

        Assert.Equal(stage["hatch"], stage.World.Get<Opens>(stage["lever"]).Value);
        Assert.Empty(stage.All("gate"));
    }

    [Fact]
    public void A_saved_placed_scene_changes_every_copy_of_it()
    {
        var files = Room("""
            "lamp": { "scene": "props/torch", "transform": { "position": [3, 0, 0] } }
            """);
        using var stage = new SceneStage(files);
        Entity placed = default;
        stage.Open("room");
        stage.Run.Scenes.Go(scene =>
        {
            scene.Spawn("room");
            placed = scene.Spawn("props/torch", Transform.At(new Vector3(0f, 0f, 9f)));
        });
        stage.Run.Ticks(1);

        Save(stage, files, "scenes/props/torch.json", """
            { "entities": { "stick": { "tag": "torch", "transform": { "position": [0, 2, 0] }, "children": { "flame": { "tag": "flame" }, "smoke": { "tag": "smoke" } } } } }
            """);

        Assert.Equal(2, stage.All("smoke").Count);
        Assert.True(stage.World.IsAlive(placed));
        Assert.Equal(new Vector3(0f, 2f, 9f), stage.World.Get<Transform>(placed).Position);
        Assert.NotNull(stage.Run.Scenes.Current!.Find(placed, "smoke"));
        // The room wrote its own place for the lamp, which the torch's file doesn't change.
        Assert.Contains(stage.All("torch"), torch => stage.World.Get<Transform>(torch).Position == new Vector3(3f, 0f, 0f));
    }

    [Fact]
    public void A_file_saved_with_a_mistake_leaves_the_open_scene_alone()
    {
        var files = Room("""
            "door": { "tag": "door" }
            """);
        using var stage = new SceneStage(files);
        stage.Open("room");

        files["scenes/room.json"] = Scene("""
            "door": { "tag": 3 }
            """);
        stage.Content.Data.Reload(new StringWriter());
        stage.Run.Ticks(1);

        Assert.Single(stage.All("door"));
    }
}
