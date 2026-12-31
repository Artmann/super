using System.Numerics;
using System.Text.Json.Nodes;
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
        ["scenes/props/torch.scene"] = Torch,
        ["scenes/pair.scene"] = Pair,
        ["scenes/room.scene"] = Scene(entities),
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

        Save(stage, files, "scenes/room.scene", Scene("""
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

        Save(stage, files, "scenes/room.scene", Scene("""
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

        Save(stage, files, "scenes/room.scene", Scene("""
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

        Save(stage, files, "scenes/room.scene", Scene("""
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

        Save(stage, files, "scenes/room.scene", Scene("""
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

        Save(stage, files, "scenes/props/torch.scene", """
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

        files["scenes/room.scene"] = Scene("""
            "door": { "tag": 3 }
            """);
        stage.Content.Data.Reload(new StringWriter());
        stage.Run.Ticks(1);

        Assert.Single(stage.All("door"));
    }

    [Fact]
    public void A_save_leaves_an_entity_with_no_transform_in_its_file_where_the_game_put_it()
    {
        var files = Room("""
            "goblin": { "tag": "goblin", "children": { "sword": { "tag": "sword" } } }
            """);
        using var stage = new SceneStage(files);
        stage.Open("room");
        stage.World.Add(stage["goblin"], Transform.At(new Vector3(5f, 0f, 0f)));

        // Any save reads the scenes again, also one of a file the goblin isn't in.
        Save(stage, files, "scenes/pair.scene", Scene("""
            "left": { "tag": "left" }
            """));
        Assert.Equal(new Vector3(5f, 0f, 0f), stage.World.Get<Transform>(stage["goblin"]).Position);

        // Nor does losing its last child, or getting its first, move it.
        Save(stage, files, "scenes/room.scene", Scene("""
            "goblin": { "tag": "goblin" }
            """));
        Save(stage, files, "scenes/room.scene", Scene("""
            "goblin": { "tag": "goblin", "children": { "shield": { "tag": "shield", "transform": { "position": [0, 1, 0] } } } }
            """));
        Assert.Equal(new Vector3(5f, 0f, 0f), stage.World.Get<Transform>(stage["goblin"]).Position);
        Assert.Equal(new Vector3(5f, 1f, 0f), stage.PlaceOf(stage["shield"]));
    }

    [Fact]
    public void A_transform_taken_out_of_the_file_goes_back_to_where_none_puts_it()
    {
        var files = Room("""
            "door": { "tag": "door", "transform": { "position": [1, 2, 3] } }
            """);
        using var stage = new SceneStage(files);
        stage.Open(scene => scene.Spawn("room", Transform.At(new Vector3(0f, 0f, 9f))));
        Assert.Equal(new Vector3(1f, 2f, 12f), stage.World.Get<Transform>(stage["door"]).Position);

        Save(stage, files, "scenes/room.scene", Scene("""
            "door": { "tag": "door" }
            """));

        Assert.Equal(new Vector3(0f, 0f, 9f), stage.World.Get<Transform>(stage["door"]).Position);
    }

    [Fact]
    public void Tidying_a_file_changes_nothing_in_the_game()
    {
        var files = Room("""
            "door": { "tag": "door", "transform": { "position": [1, 0, 0], "scale": 2 } }
            """);
        using var stage = new SceneStage(files);
        stage.Open("room");
        stage.World.Add(stage["door"], Transform.At(new Vector3(7f, 0f, 0f)));

        // The keys in another order, a number written another way, and a default written out.
        Save(stage, files, "scenes/room.scene", Scene("""
            "door": { "transform": { "scale": 2.0, "rotation": [0, 0, 0], "position": [1.0, 0, 0] }, "tag": "door" }
            """));

        Assert.Equal(new Vector3(7f, 0f, 0f), stage.World.Get<Transform>(stage["door"]).Position);
    }

    [Fact]
    public void A_new_entity_under_one_the_game_destroyed_is_not_made()
    {
        var files = Room("""
            "anvil": { "tag": "anvil" },
            "chest": { "tag": "chest" }
            """);
        using var stage = new SceneStage(files);
        stage.Open("room");
        var scene = stage.Run.Scenes.Current!;
        // The world's first entity is what an entity that was never set says it is, so it must not stand for one not made.
        Assert.Equal(default, stage["anvil"]);
        stage.World.Destroy(stage["chest"]);
        int before = stage.World.Count;

        Save(stage, files, "scenes/room.scene", Scene("""
            "anvil": { "tag": "anvil" },
            "chest": { "tag": "chest", "children": { "gem": { "tag": "gem", "children": { "glow": { "tag": "glow" } } } } }
            """));

        Assert.Empty(stage.All("gem"));
        Assert.Empty(stage.All("glow"));
        Assert.Null(scene.Find("chest/gem"));
        Assert.Null(scene.Find("chest/gem/glow"));
        Assert.Equal(before, stage.World.Count);
    }

    [Fact]
    public void A_handler_finds_the_scenes_entities_by_path_while_the_scene_is_built()
    {
        using var stage = new SceneStage(Room("""
            "door": { "tag": "door" },
            "lever": { "tag": "lever", "opens": "door" }
            """));
        Entity? found = null;
        stage.World.OnAdded<Opens>(_ => found = stage.Run.Scenes.Current!.Find("door"));

        stage.Open("room");

        Assert.Equal(stage["door"], found);
    }

    [Fact]
    public void A_handler_that_throws_leaves_a_scene_that_still_follows_its_file()
    {
        var files = Room("""
            "door": { "tag": "door" }
            """);
        using var stage = new SceneStage(files);
        stage.Open("room");
        bool throws = true;
        stage.World.OnAdded<Opens>(_ =>
        {
            if (throws)
            {
                throw new InvalidOperationException("The handler threw.");
            }
        });
        files["scenes/room.scene"] = Scene("""
            "door": { "tag": "door" },
            "lever": { "tag": "lever", "opens": "door" }
            """);
        Assert.True(stage.Content.Data.Reload(new StringWriter()));
        Assert.Throws<InvalidOperationException>(() => stage.Run.Ticks(1));
        throws = false;

        Save(stage, files, "scenes/room.scene", Scene("""
            "door": { "tag": "door" },
            "lever": { "tag": "lever", "opens": "door", "transform": { "position": [2, 0, 0] } }
            """));

        Assert.Equal(new Vector3(2f, 0f, 0f), stage.World.Get<Transform>(stage["lever"]).Position);
    }

    [Fact]
    public void A_mistake_is_said_in_the_log_and_the_scene_follows_again_once_it_is_mended()
    {
        var files = Room("""
            "door": { "tag": "door" }
            """);
        using var stage = new SceneStage(files);
        stage.Open("room");
        var log = new StringWriter();

        files["scenes/room.scene"] = Scene("""
            "door": { "tag": 3 },
            "lamp": { "tag": "lamp" }
            """);
        Assert.True(stage.Content.Data.Reload(log));
        stage.Run.Ticks(1);

        Assert.Contains("the scenes are as they were", log.ToString());
        Assert.Contains("scenes/room.scene:1: door tag", log.ToString());
        Assert.Empty(stage.All("lamp"));

        Save(stage, files, "scenes/room.scene", Scene("""
            "door": { "tag": "door" },
            "lamp": { "tag": "lamp" }
            """));

        Assert.Single(stage.All("lamp"));
        Assert.Single(stage.All("door"));
    }

    [SceneComponent]
    internal record struct Guard(Entity Post, int Bravery = 1);

    [Fact]
    public void Only_the_fields_a_file_changed_change_in_the_game()
    {
        var files = Room("""
            "enemy": { "tag": "enemy", "transform": { "position": [1, 0, 0], "scale": 2 }, "pointLight": { "color": [1, 1, 1], "range": 3, "radius": 0.1, "falloff": { "fadeStart": 0.5, "curve": 2 } } }
            """);
        using var stage = new SceneStage(files);
        stage.Open("room");
        var enemy = stage["enemy"];
        stage.World.Get<Transform>(enemy).Position = new Vector3(5f, 0f, 0f);
        ref var light = ref stage.World.Get<PointLight>(enemy);
        light = light with { Color = new Vector3(1f, 0f, 0f), Falloff = light.Falloff!.Value with { FadeStart = 0.25f } };

        Save(stage, files, "scenes/room.scene", Scene("""
            "enemy": { "tag": "enemy", "transform": { "position": [1, 0, 0], "rotation": [0, 90, 0], "scale": 2 }, "pointLight": { "color": [1, 1, 1], "range": 8, "radius": 0.1, "falloff": { "fadeStart": 0.5, "curve": 4 } } }
            """));

        var place = stage.World.Get<Transform>(enemy);
        Assert.Equal(new Vector3(5f, 0f, 0f), place.Position);
        Assert.Equal(MathF.Sqrt(0.5f), place.Rotation.Y, 1e-5f);
        Assert.Equal(new Vector3(2f), place.Scale);
        var now = stage.World.Get<PointLight>(enemy);
        Assert.Equal((new Vector3(1f, 0f, 0f), 8f, 0.25f, 4f), (now.Color, now.Range, now.Falloff!.Value.FadeStart, now.Falloff.Value.Curve));
    }

    [Fact]
    public void A_field_taken_out_of_the_file_goes_back_to_its_default_and_one_written_as_that_changes_nothing()
    {
        var files = Room("""
            "a": { "tag": "a", "model": { "value": "sphere", "opacity": 0.5 } },
            "post": { "tag": "post", "guard": { "post": "a", "bravery": 7 } }
            """);
        using var stage = new SceneStage(files);
        stage.Open("room");
        stage.World.Get<Model>(stage["a"]).Color = new Vector3(1f, 0f, 0f);

        Save(stage, files, "scenes/room.scene", Scene("""
            "a": { "tag": "a", "model": { "value": "sphere", "color": null } },
            "post": { "tag": "post", "guard": { "post": "a" } }
            """));

        var model = stage.World.Get<Model>(stage["a"]);
        Assert.Null(model.Opacity);
        Assert.Equal(new Vector3(1f, 0f, 0f), model.Color);
        Assert.Equal(1, stage.World.Get<Guard>(stage["post"]).Bravery);
    }

    [Fact]
    public void A_copy_that_code_placed_keeps_where_it_went_when_its_file_only_turns_it()
    {
        var files = Room("");
        using var stage = new SceneStage(files);
        stage.Open(scene => scene.Spawn("props/torch", Transform.At(new Vector3(0f, 0f, 9f))));
        var torch = stage["torch"];
        stage.World.Get<Transform>(torch).Position = new Vector3(4f, 4f, 4f);

        Save(stage, files, "scenes/props/torch.scene", Scene("""
            "torch": { "tag": "torch", "transform": { "position": [0, 1, 0], "rotation": [0, 90, 0] }, "children": { "flame": { "tag": "flame" } } }
            """));
        Assert.Equal(new Vector3(4f, 4f, 4f), stage.World.Get<Transform>(torch).Position);
        Assert.Equal(MathF.Sqrt(0.5f), stage.World.Get<Transform>(torch).Rotation.Y, 1e-5f);

        // A new place in the file counts from where it was put.
        Save(stage, files, "scenes/props/torch.scene", Scene("""
            "torch": { "tag": "torch", "transform": { "position": [0, 2, 0], "rotation": [0, 90, 0] }, "children": { "flame": { "tag": "flame" } } }
            """));
        Assert.Equal(new Vector3(0f, 2f, 9f), stage.World.Get<Transform>(torch).Position);
    }

    [Fact]
    public void A_component_that_names_an_entity_keeps_the_fields_its_file_did_not_change()
    {
        var files = Room("""
            "guard": { "tag": "guard", "guard": { "post": "door", "bravery": 2 } }, "door": { "tag": "door" }, "gate": { "tag": "gate" }
            """);
        using var stage = new SceneStage(files);
        stage.Open("room");
        var guard = stage["guard"];
        stage.World.Get<Guard>(guard).Bravery = 9;

        Save(stage, files, "scenes/room.scene", Scene("""
            "guard": { "tag": "guard", "guard": { "post": "gate", "bravery": 2 } }, "door": { "tag": "door" }, "gate": { "tag": "gate" }
            """));
        Assert.Equal(new Guard(stage["gate"], 9), stage.World.Get<Guard>(guard));

        stage.World.Get<Guard>(guard).Post = stage["door"];
        Save(stage, files, "scenes/room.scene", Scene("""
            "guard": { "tag": "guard", "guard": { "post": "gate", "bravery": 3 } }, "door": { "tag": "door" }, "gate": { "tag": "gate" }
            """));
        Assert.Equal(new Guard(stage["door"], 3), stage.World.Get<Guard>(guard));
    }

    [Fact]
    public void A_changed_component_that_the_game_took_off_is_added_whole()
    {
        var files = Room("""
            "a": { "tag": "a", "model": { "value": "sphere", "opacity": 0.5 } }
            """);
        using var stage = new SceneStage(files);
        stage.Open("room");
        stage.World.Remove<Model>(stage["a"]);

        Save(stage, files, "scenes/room.scene", Scene("""
            "a": { "tag": "a", "model": { "value": "sphere", "opacity": 0.25 } }
            """));

        Assert.Equal(new Model(ModelRef.Sphere, Opacity: 0.25f), stage.World.Get<Model>(stage["a"]));
    }

    [Fact]
    public void A_component_with_a_form_for_files_keeps_what_the_game_set_unless_that_does_not_fit()
    {
        var files = Room("""
            "a": { "tag": "a", "ambienceZone": { "size": [2, 2, 2], "fade": 1 } }
            """);
        using var stage = new SceneStage(files);
        stage.Open("room");
        var a = stage["a"];
        stage.World.Add(a, AmbienceZone.Box(new Vector3(2f), 1f) with { Priority = 6 });

        Save(stage, files, "scenes/room.scene", Scene("""
            "a": { "tag": "a", "ambienceZone": { "size": [2, 2, 2], "fade": 3 } }
            """));
        Assert.Equal(AmbienceZone.Box(new Vector3(2f), 3f) with { Priority = 6 }, stage.World.Get<AmbienceZone>(a));

        // A ball has no size, so the file's zone is there instead.
        stage.World.Add(a, AmbienceZone.Sphere(5f, 3f) with { Priority = 6 });
        Save(stage, files, "scenes/room.scene", Scene("""
            "a": { "tag": "a", "ambienceZone": { "size": [4, 4, 4], "fade": 3 } }
            """));
        Assert.Equal(AmbienceZone.Box(new Vector3(4f), 3f), stage.World.Get<AmbienceZone>(a));
    }

    [SceneComponent]
    internal record struct Sign(string? Says = "Welcome");

    [Fact]
    public void A_field_set_to_null_is_not_one_that_was_left_out()
    {
        var files = Room("""
            "a": { "tag": "a", "sign": {} }
            """);
        using var stage = new SceneStage(files);
        stage.Open("room");
        Assert.Equal("Welcome", stage.World.Get<Sign>(stage["a"]).Says);

        Save(stage, files, "scenes/room.scene", Scene("""
            "a": { "tag": "a", "sign": { "says": null } }
            """));

        Assert.Null(stage.World.Get<Sign>(stage["a"]).Says);
    }

    [Fact]
    public void A_mask_of_meshes_goes_with_the_model_it_is_of()
    {
        using var stage = new SceneStage(new MemoryContent());
        var components = stage.Content.Data.Scenes.Components;
        Assert.True(components.Types.TryGet("model", out var type));
        var (goblin, troll) = (new Model(ModelRef.Cube, Meshes: new MeshMask(1, 3, [0])), new Model(ModelRef.Sphere, Meshes: new MeshMask(2, 5, [4])));
        SceneComponent Written(string model, Model made) => new(type, JsonNode.Parse($"{{ \"value\": \"{model}\", \"meshes\": [\"head\"] }}")!.AsObject(), made);

        var now = (Model)new FieldChanges(components).Over(goblin with { Opacity = 0.5f }, Written("goblin.glb", goblin), Written("troll.glb", troll), troll);

        Assert.Equal(troll with { Opacity = 0.5f }, now);
    }

    [SceneComponent]
    internal record struct Vigor(int Value);

    [SceneComponent]
    internal record struct Mail(int Value);

    [Fact]
    public void A_component_another_one_requires_goes_back_to_what_that_brings_when_the_file_drops_it()
    {
        var files = Room("""
            "knight": { "tag": "knight", "vigor": 10, "mail": 5 },
            "squire": { "tag": "squire", "mail": 5 }
            """);
        using var stage = new SceneStage(files);
        stage.World.Require<Vigor, Mail>(new Mail(1));
        stage.Open("room");

        Save(stage, files, "scenes/room.scene", Scene("""
            "knight": { "tag": "knight", "vigor": 10 },
            "squire": { "tag": "squire" }
            """));

        // As a rebuild would have it: the knight's vigor brings mail, and nothing brings the squire any.
        Assert.Equal(new Mail(1), stage.World.Get<Mail>(stage["knight"]));
        Assert.False(stage.World.Has<Mail>(stage["squire"]));
    }

    [Fact]
    public void Scenes_with_a_mistake_said_can_still_be_built_after_the_game_let_a_model_go()
    {
        var files = new MemoryContent { ["scenes/room.scene"] = Scene("""
            "door": { "tag": "door", "model": "models/door.glb" }
            """) };
        using var stage = new SceneStage(files, "models/door.glb");
        stage.Open("room");
        files["scenes/room.scene"] = Scene("""
            "door": { "tag": 3 }
            """);
        var log = new StringWriter();
        Assert.True(stage.Content.Data.Reload(log));
        Assert.Contains("the scenes are as they were", log.ToString());
        stage.Run.Ticks(1);

        // Letting a model go has every scene name its models anew, which must not read the file with the mistake.
        stage.Content.Models.Unload(stage.World.Get<Model>(stage["door"]).Value);
        stage.Open("room");

        Assert.Equal(stage.Content.Model("models/door.glb"), stage.World.Get<Model>(stage["door"]).Value);
    }

    /// <summary>Content with one file that can't be read for a while, as one that's still being saved.</summary>
    private sealed class HalfSaved(MemoryContent files, string locked) : IContentFiles
    {
        public bool Locked { get; set; }

        public ContentKind? KindOf(string name) => files.KindOf(name);

        public IReadOnlyList<string>? List(string folder) => files.List(folder);

        public byte[] Read(string name) => Locked && name == locked ? throw new IOException($"{name} is in use.") : files.Read(name);
    }

    private sealed record Item(string Id, int Power);

    [Fact]
    public void A_scene_file_that_is_still_being_saved_doesnt_hold_back_word_of_the_catalogs()
    {
        var files = new MemoryContent
        {
            ["scenes/room.scene"] = Scene("""
                "door": { "tag": "door" }
                """),
            ["items/axe.json"] = """{ "id": "axe", "power": 1 }""",
        };
        var saving = new HalfSaved(files, "scenes/room.scene");
        using var run = HeadlessGame.Create<SceneStage.Quiet>(1, services => services.AddContentFiles(saving));
        var items = run.Game.Content.LoadAll<Item>("items");
        int told = 0;
        items.OnChange(() => told++);
        run.Scenes.Go("room");
        run.Ticks(1);

        files["items/axe.json"] = """{ "id": "axe", "power": 5 }""";
        saving.Locked = true;
        Assert.False(run.Game.Content.Data.Reload(new StringWriter()));

        Assert.Equal(5, items["axe"].Power);
        Assert.Equal(1, told);
        Assert.True(run.Game.Content.Data.Live.ReloadWanted);

        saving.Locked = false;
        Assert.True(run.Game.Content.Data.Reload(new StringWriter()));
    }
}
