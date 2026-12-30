using Super.Testing;

namespace Super.Tests.SceneFiles;

/// <summary>Taking an entity or a component out of a placed scene, with a path set to null beside <c>scene</c>.</summary>
public class SceneTakeOutTests
{
    private const string Torch = """
        {
          "entities": {
            "torch": {
              "tag": "torch",
              "hidden": {},
              "children": {
                "flame": {
                  "tag": "flame",
                  "pointLight": { "color": [1, 0.6, 0.2], "range": 6, "radius": 0.1, "falloff": { "fadeStart": 0.5, "curve": 2 } },
                  "children": { "spark": { "tag": "spark" } }
                },
                "moth": { "tag": "moth", "opens": "torch/flame" }
              }
            }
          }
        }
        """;

    private const string Pair = """
        { "entities": { "left": { "tag": "left" }, "right": { "tag": "right" } } }
        """;

    private static MemoryContent Room(string entities) => new()
    {
        ["scenes/props/torch.scene"] = Torch,
        ["scenes/pair.scene"] = Pair,
        ["scenes/room.scene"] = $"{{ \"entities\": {{\n{entities}\n}} }}",
    };

    private static SceneStage Open(string entities)
    {
        var stage = new SceneStage(Room(entities));
        stage.Open("room");
        return stage;
    }

    private static string Mistake(string entities) => Assert.Single(SceneStage.Mistakes(Room(entities)));

    [Fact]
    public void A_removed_entity_is_not_spawned()
    {
        using var stage = Open(""" "lamp": { "scene": "props/torch", "moth": null } """);

        Assert.Empty(stage.All("moth"));
        Assert.Single(stage.All("torch"));
        Assert.Single(stage.All("flame"));
    }

    [Fact]
    public void A_removed_entity_takes_its_children_with_it()
    {
        using var stage = Open(""" "lamp": { "scene": "props/torch", "moth": null, "flame": null } """);

        Assert.Empty(stage.All("flame"));
        Assert.Empty(stage.All("spark"));
        Assert.Single(stage.All("torch"));
    }

    [Fact]
    public void An_entity_deeper_in_is_removed_by_its_path()
    {
        using var stage = Open(""" "lamp": { "scene": "props/torch", "flame/spark": null } """);

        Assert.Empty(stage.All("spark"));
        Assert.Single(stage.All("flame"));
    }

    [Fact]
    public void A_removed_component_is_not_on_the_entity()
    {
        using var stage = Open(""" "lamp": { "scene": "props/torch", "hidden": null, "flame/pointLight": null } """);

        Assert.False(stage.World.Has<Hidden>(stage["torch"]));
        Assert.False(stage.World.Has<PointLight>(stage["flame"]));
        Assert.Single(stage.All("spark"));
    }

    [Fact]
    public void One_of_several_top_entities_is_removed_by_its_name()
    {
        using var stage = Open(""" "doors": { "scene": "pair", "left": null } """);

        Assert.Empty(stage.All("left"));
        Assert.Single(stage.All("right"));
    }

    [Fact]
    public void The_scene_that_was_placed_keeps_what_another_took_out()
    {
        using var stage = Open("""
            "bare": { "scene": "props/torch", "moth": null, "flame": null },
            "whole": { "scene": "props/torch" }
            """);

        Assert.Single(stage.All("flame"));
        Assert.Equal(2, stage.All("torch").Count);
    }

    [Fact]
    public void Removing_what_is_not_there_is_an_error()
    {
        Assert.Equal(
            "scenes/room.scene:2: lamp ember would take out ember, but props/torch has no entity or component there",
            Mistake(""" "lamp": { "scene": "props/torch", "ember": null } """));
        Assert.Equal(
            "scenes/room.scene:2: lamp flame/sound would take out flame/sound, but props/torch has no entity or component there",
            Mistake(""" "lamp": { "scene": "props/torch", "flame/sound": null } """));
    }

    [Fact]
    public void A_path_that_points_at_a_removed_entity_is_an_error_naming_both()
    {
        Assert.Equal(
            "scenes/room.scene:2: lamp flame takes out lamp/flame, but lamp/moth opens points at lamp/flame",
            Mistake(""" "lamp": { "scene": "props/torch", "flame": null } """));
    }

    [Fact]
    public void Null_without_a_placed_scene_is_still_a_mistake()
    {
        string mistake = Mistake(""" "lamp": { "hidden": null } """);

        Assert.StartsWith("scenes/room.scene:2: lamp hidden", mistake);
    }

    [Fact]
    public void Saving_a_removal_while_running_destroys_the_entity()
    {
        var files = Room(""" "lamp": { "scene": "props/torch" } """);
        using var stage = new SceneStage(files);
        stage.Open("room");
        var (torch, moth) = (stage["torch"], stage["moth"]);

        files["scenes/room.scene"] = """{ "entities": { "lamp": { "scene": "props/torch", "moth": null, "hidden": null } } }""";
        Assert.True(stage.Content.Data.Reload(new StringWriter()));
        stage.Run.Ticks(1);

        Assert.False(stage.World.IsAlive(moth));
        Assert.Equal(torch, stage["torch"]);
        Assert.False(stage.World.Has<Hidden>(torch));
    }
}
