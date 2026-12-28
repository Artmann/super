using System.Numerics;
using Super.Testing;

namespace Super.Tests.SceneFiles;

public class SceneFileTests
{
    private const float Close = 1e-5f;

    [Fact]
    public void Go_builds_the_file_at_the_end_of_the_tick()
    {
        using var stage = new SceneStage(new MemoryContent { ["scenes/room.scene"] = """{ "entities": { "door": { "tag": "door" } } }""" });

        stage.Run.Scenes.Go("room");
        Assert.Empty(stage.All("door"));
        stage.Run.Ticks(1);

        Assert.Single(stage.All("door"));
    }

    [Fact]
    public void The_next_scene_takes_a_files_entities_away()
    {
        using var stage = new SceneStage(new MemoryContent
        {
            ["scenes/room.scene"] = """{ "entities": { "door": { "tag": "door", "children": { "handle": { "tag": "handle" } } } } }""",
            ["scenes/hall.scene"] = """{ "entities": { "rug": { "tag": "rug" } } }""",
        });
        stage.Open("room");
        var (door, handle) = (stage["door"], stage["handle"]);

        stage.Open("hall");

        Assert.False(stage.World.IsAlive(door));
        Assert.False(stage.World.IsAlive(handle));
        Assert.Single(stage.All("rug"));
    }

    [Fact]
    public void Rebuild_builds_the_file_again()
    {
        using var stage = new SceneStage(new MemoryContent { ["scenes/room.scene"] = """{ "entities": { "door": { "tag": "door" } } }""" });
        stage.Open("room");
        var first = stage["door"];

        stage.Run.Scenes.Rebuild();
        stage.Run.Ticks(1);

        Assert.NotEqual(first, stage["door"]);
    }

    [Fact]
    public void A_file_can_have_comments_trailing_commas_and_its_schema()
    {
        using var stage = new SceneStage(new MemoryContent
        {
            ["scenes/room.scene"] = """
                // The first room.
                {
                  "$schema": "../.schemas/scenes.schema.json",
                  "entities": {
                    /* The way out. */
                    "door": { "tag": "door", },
                  },
                }
                """,
        });

        Assert.Single(stage.Open("room").All("door"));
    }

    [Fact]
    public void A_transform_has_degrees_and_a_scale_of_one_number_or_three()
    {
        using var stage = new SceneStage(new MemoryContent
        {
            ["scenes/room.scene"] = """
                {
                  "entities": {
                    "a": { "tag": "a", "transform": { "position": [1, 2, 3], "rotation": [0, 90, 0], "scale": 0.5 } },
                    "b": { "tag": "b", "transform": { "scale": [1, 2, 3] } },
                    "c": { "tag": "c", "transform": {} },
                  },
                }
                """,
        });
        stage.Open("room");

        var a = stage.World.Get<Transform>(stage["a"]);
        Assert.Equal(new Vector3(1f, 2f, 3f), a.Position);
        Assert.Equal(new Vector3(0.5f), a.Scale);
        // A quarter turn round y takes what pointed along +z to +x.
        AssertClose(Vector3.UnitX, Vector3.Transform(Vector3.UnitZ, a.Rotation));
        Assert.Equal(new Transform(Vector3.Zero, Quaternion.Identity, new Vector3(1f, 2f, 3f)), stage.World.Get<Transform>(stage["b"]));
        Assert.Equal(Transform.Identity, stage.World.Get<Transform>(stage["c"]));
    }

    [Fact]
    public void A_rotation_turns_round_z_then_x_then_y()
    {
        using var stage = new SceneStage(new MemoryContent
        {
            ["scenes/room.scene"] = """{ "entities": { "a": { "tag": "a", "transform": { "rotation": [90, 90, 0] } } } }""",
        });
        stage.Open("room");

        // Round x takes +y to +z, and then round y takes that to +x.
        AssertClose(Vector3.UnitX, Vector3.Transform(Vector3.UnitY, stage.World.Get<Transform>(stage["a"]).Rotation));
    }

    [Fact]
    public void A_model_is_written_as_its_name_or_with_its_other_fields()
    {
        using var stage = new SceneStage(
            new MemoryContent
            {
                ["scenes/room.scene"] = """
                    {
                      "entities": {
                        "plain": { "tag": "plain", "model": "models/door.glb", "static": {} },
                        "tinted": { "tag": "tinted", "model": { "value": "models/door.glb", "color": [1, 0, 0], "fade": { "start": 20, "end": 30 } } },
                      },
                    }
                    """,
            },
            "models/door.glb");
        stage.Open("room");
        var door = stage.Content.Model("models/door.glb");

        Assert.Equal(new Model(door), stage.World.Get<Model>(stage["plain"]));
        Assert.Equal(new Model(door, Vector3.UnitX, Fade: new Rendition.DistanceFade(20f, 30f)), stage.World.Get<Model>(stage["tinted"]));
        Assert.True(stage.World.Has<Static>(stage["plain"]));
        // What a component brings when code spawns it comes here too.
        Assert.Equal(Transform.Identity, stage.World.Get<Transform>(stage["plain"]));
    }

    [Fact]
    public void Children_count_from_their_parent_even_through_one_with_no_transform()
    {
        using var stage = new SceneStage(new MemoryContent
        {
            ["scenes/room.scene"] = """
                {
                  "entities": {
                    "door": {
                      "transform": { "position": [10, 0, 0] },
                      "children": {
                        "side": {
                          "tag": "side",
                          "children": { "handle": { "tag": "handle", "transform": { "position": [0, 1, 0] } } },
                        },
                      },
                    },
                  },
                }
                """,
        });
        stage.Open("room");

        Assert.Equal(stage["side"], stage.World.Get<Parent>(stage["handle"]).Value);
        AssertClose(new Vector3(10f, 1f, 0f), stage.PlaceOf(stage["handle"]));
    }

    [Fact]
    public void An_entity_with_no_transform_and_no_children_gets_none()
    {
        using var stage = new SceneStage(new MemoryContent { ["scenes/room.scene"] = """{ "entities": { "rules": { "tag": "rules" } } }""" });

        Assert.False(stage.Open("room").World.Has<Transform>(stage["rules"]));
    }

    [Fact]
    public void A_component_names_an_entity_by_its_path_wherever_it_is_in_the_file()
    {
        using var stage = new SceneStage(new MemoryContent
        {
            ["scenes/room.scene"] = """
                {
                  "entities": {
                    "lever": { "tag": "lever", "opens": "door/lock" },
                    "door": { "tag": "door", "children": { "lock": { "tag": "lock", "opens": { "value": "door" } } } },
                  },
                }
                """,
        });
        stage.Open("room");

        Assert.Equal(stage["lock"], stage.World.Get<Opens>(stage["lever"]).Value);
        Assert.Equal(stage["door"], stage.World.Get<Opens>(stage["lock"]).Value);
    }

    [Fact]
    public void Entities_can_be_named_in_lists_and_left_out()
    {
        using var stage = new SceneStage(new MemoryContent
        {
            ["scenes/room.scene"] = """
                {
                  "entities": {
                    "guard": { "tag": "guard", "watches": { "all": ["a", "b"], "first": null, "named": { "left": "a" } } },
                    "a": { "tag": "a" },
                    "b": { "tag": "b", "watches": { "all": [], "first": "a" } },
                  },
                }
                """,
        });
        stage.Open("room");
        var guard = stage.World.Get<Watches>(stage["guard"]);

        Assert.Equal([stage["a"], stage["b"]], guard.All);
        Assert.Null(guard.First);
        Assert.Equal(stage["a"], guard.Named!["left"]);
        Assert.Equal(stage["a"], stage.World.Get<Watches>(stage["b"]).First);
    }

    [SceneComponent]
    private record struct Watches(IReadOnlyList<Entity> All, Entity? First = null, Dictionary<string, Entity>? Named = null);

    [Fact]
    public void A_handler_sees_the_whole_scene()
    {
        using var stage = new SceneStage(new MemoryContent
        {
            ["scenes/room.scene"] = """{ "entities": { "lever": { "opens": "door" }, "door": { "tag": "door" } } }""",
        });
        string? seen = null;
        stage.World.OnAdded<Opens>(lever => seen = stage.World.Get<Tag>(stage.World.Get<Opens>(lever).Value).Value);

        stage.Open("room");

        Assert.Equal("door", seen);
    }

    [Fact]
    public void Sounds_ambiences_and_textures_are_written_as_their_names()
    {
        var files = new MemoryContent
        {
            ["audio/rain.ambience.json"] = """{ "layers": [{ "file": "rain.wav" }] }""",
            ["scenes/room.scene"] = """
                {
                  "entities": {
                    "fire": { "tag": "fire", "sound": { "clip": "audio/rain.wav", "far": 12 } },
                    "sky": { "tag": "sky", "ambience": "audio/rain.ambience.json" },
                  },
                }
                """,
        };
        files.Add("audio/rain.wav", Audio.SteadyWav.Make(0.1));
        using var stage = new SceneStage(files);
        stage.Open("room");

        Assert.Equal(new Sound(stage.Content.Sounds.Sound("audio/rain.wav"), Far: 12), stage.World.Get<Sound>(stage["fire"]));
        Assert.Equal(stage.Content.Sounds.Ambience("audio/rain.ambience.json"), stage.World.Get<Ambience>(stage["sky"]).Value);
    }

    [Fact]
    public void A_scene_names_a_model_again_after_the_game_let_it_go()
    {
        using var stage = new SceneStage(
            new MemoryContent { ["scenes/room.scene"] = """{ "entities": { "door": { "tag": "door", "model": "models/door.glb" } } }""" },
            "models/door.glb");
        stage.Open("room");
        stage.Content.Models.Unload(stage.World.Get<Model>(stage["door"]).Value);

        stage.Open("room");

        Assert.Equal(stage.Content.Model("models/door.glb"), stage.World.Get<Model>(stage["door"]).Value);
    }

    [Fact]
    public void A_name_with_no_file_stops_at_the_call()
    {
        using var stage = new SceneStage(new MemoryContent());

        var error = Assert.Throws<ContentException>(() => stage.Run.Scenes.Go("cript"));

        Assert.Equal(["scenes/cript.scene isn't in the cooked content. Check the name, including its case and extension."], error.Problems);
    }

    [Fact]
    public void A_file_with_a_mistake_stops_every_time_and_leaves_the_open_scene()
    {
        using var stage = new SceneStage(new MemoryContent
        {
            ["scenes/room.scene"] = """{ "entities": { "door": { "tag": "door" } } }""",
            ["scenes/hall.scene"] = """{ "entities": { "rug": { "tag": 3 } } }""",
        });
        stage.Open("room");

        Assert.Throws<ContentException>(() => stage.Run.Scenes.Go("hall"));
        Assert.Throws<ContentException>(() => stage.Run.Scenes.Go("hall"));
        stage.Run.Ticks(1);

        Assert.Single(stage.All("door"));
        Assert.Equal(1, stage.Run.Scenes.Current!.Id);
    }

    [Fact]
    public void A_reload_changes_the_open_scene_at_the_end_of_the_tick()
    {
        var files = new MemoryContent { ["scenes/room.scene"] = """{ "entities": { "door": { "tag": "old" } } }""" };
        using var stage = new SceneStage(files);
        stage.Open("room");
        var door = stage["old"];

        files["scenes/room.scene"] = """{ "entities": { "door": { "tag": "new" } } }""";
        var log = new StringWriter();
        Assert.True(stage.Content.Data.Reload(log));

        Assert.Equal($"Content reloaded.{Environment.NewLine}", log.ToString());
        Assert.Single(stage.All("old"));
        stage.Run.Ticks(1);
        Assert.Empty(stage.All("old"));
        Assert.Equal(door, stage["new"]);
        Assert.Equal(1, stage.Run.Scenes.Current!.Id);
    }

    [Fact]
    public void A_reload_with_a_mistake_says_so_and_keeps_the_scene()
    {
        var files = new MemoryContent { ["scenes/room.scene"] = """{ "entities": { "door": { "tag": "old" } } }""" };
        using var stage = new SceneStage(files);
        stage.Open("room");

        files["scenes/room.scene"] = """{ "entities": { "door": { "tag": 3 } } }""";
        var log = new StringWriter();
        stage.Content.Data.Reload(log);
        stage.Run.Scenes.Rebuild();
        stage.Run.Ticks(1);

        Assert.Contains("scenes/room.scene:1: door tag must be text", log.ToString());
        Assert.Single(stage.All("old"));
        Assert.True(stage.Content.Data.Live.Failing);
        Assert.Equal(0, stage.Content.Data.Live.GoodReloads);
    }

    [Fact]
    public void A_scene_can_point_at_a_record_loaded_after_it()
    {
        using var stage = new SceneStage(new MemoryContent
        {
            ["scenes/room.scene"] = """{ "entities": { "chest": { "tag": "chest", "holds": "axe" } } }""",
            ["items/axe.json"] = """{ "id": "axe" }""",
        });
        stage.Run.Scenes.Go("room");
        stage.Content.LoadAll<Item>("items");
        stage.Run.Ticks(1);

        Assert.Equal("axe", stage.World.Get<Holds>(stage["chest"]).Value.Id);
    }

    [Fact]
    public void A_scene_that_points_at_no_record_stops()
    {
        using var stage = new SceneStage(new MemoryContent
        {
            ["scenes/room.scene"] = """{ "entities": { "chest": { "holds": "saw" } } }""",
            ["items/axe.json"] = """{ "id": "axe" }""",
        });
        stage.Content.LoadAll<Item>("items");

        var error = Assert.Throws<ContentException>(() => stage.Run.Scenes.Go("room"));

        Assert.Equal(["scenes/room.scene:1: chest holds points at saw, but there is no Item called that"], error.Problems);
    }

    private sealed record Item(string Id);

    [SceneComponent]
    private record struct Holds(Ref<Item> Value);

    private static void AssertClose(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < Close, $"Expected {expected}, but it is {actual}.");
}
