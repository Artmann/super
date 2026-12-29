using System.Numerics;
using Super.Testing;

namespace Super.Tests.SceneFiles;

/// <summary>Files in <c>content/prefabs</c>, which are placed and never gone to.</summary>
public class PrefabTests
{
    private const string Torch = """
        {
          "entities": {
            "torch": {
              "tag": "torch",
              "transform": { "position": [0, 1, 0], "scale": 0.5 },
              "children": { "flame": { "tag": "flame", "pointLight": { "color": [1, 1, 1], "range": 6 } } }
            }
          }
        }
        """;

    private static string Entities(string entities) => $"{{ \"entities\": {{\n{entities}\n}} }}";

    private static MemoryContent Room(string entities) => new()
    {
        ["prefabs/props/torch.prefab"] = Torch,
        ["scenes/room.scene"] = Entities(entities),
    };

    [Fact]
    public void A_scene_places_a_prefab_and_changes_only_what_it_writes()
    {
        using var stage = new SceneStage(Room("""
            "left": { "prefab": "props/torch", "transform": { "position": [5, 0, 0] }, "flame/pointLight": { "range": 9 } },
            "right": { "prefab": "props/torch", "tag": "right", "flame": null }
            """));
        stage.Open("room");

        var left = stage.World.Get<Transform>(stage["torch"]);
        Assert.Equal((new Vector3(5f, 0f, 0f), new Vector3(0.5f)), (left.Position, left.Scale));
        Assert.Equal(9f, stage.World.Get<PointLight>(stage["flame"]).Range);
        Assert.Equal(new Vector3(0f, 1f, 0f), stage.World.Get<Transform>(stage["right"]).Position);
    }

    [Fact]
    public void A_scene_and_a_prefab_can_have_the_same_name()
    {
        var files = Room(""" "a": { "prefab": "props/torch" }, "b": { "scene": "props/torch" } """);
        files["scenes/props/torch.scene"] = Entities(""" "other": { "tag": "other" } """);
        using var stage = new SceneStage(files);
        stage.Open("room");

        Assert.Single(stage.All("torch"));
        Assert.Single(stage.All("other"));
    }

    [Fact]
    public void A_variant_places_a_prefab_and_what_places_that_reaches_into_both()
    {
        var files = Room(""" "blue": { "prefab": "props/torch-blue", "flame/pointLight": { "radius": 0.3 } } """);
        files["prefabs/props/torch-blue.prefab"] = Entities(""" "torch-blue": { "prefab": "props/torch", "flame/pointLight": { "color": [0, 0, 1] } } """);
        using var stage = new SceneStage(files);
        stage.Open("room");

        var light = stage.World.Get<PointLight>(stage["flame"]);
        Assert.Equal((new Vector3(0f, 0f, 1f), 6f, 0.3f), (light.Color, light.Range, light.Radius));
    }

    [Fact]
    public void Code_places_a_prefab_and_finds_what_is_in_it()
    {
        using var stage = new SceneStage(Room(string.Empty));
        Entity torch = default;
        stage.Open(scene => torch = scene.SpawnPrefab("props/torch", Transform.At(new Vector3(3f, 0f, 0f))));

        Assert.Equal(stage["torch"], torch);
        Assert.Equal(new Vector3(3f, 1f, 0f), stage.World.Get<Transform>(torch).Position);
        Assert.Equal(stage["flame"], stage.Run.Scenes.Current!.Find(torch, "flame"));
    }

    [Fact]
    public void A_prefab_spawned_from_Scenes_outlives_Go_and_one_of_a_scene_does_not()
    {
        using var stage = new SceneStage(Room(string.Empty));
        stage.Open(scene => scene.SpawnPrefab("props/torch"));
        var lasting = stage.Run.Scenes.SpawnPrefab("props/torch");
        Assert.Equal(2, stage.All("torch").Count);

        stage.Open("room");

        Assert.Equal(lasting, stage["torch"]);
    }

    [Fact]
    public void A_copy_follows_its_file_when_that_is_saved()
    {
        var files = Room(""" "a": { "prefab": "props/torch" } """);
        using var stage = new SceneStage(files);
        stage.Open("room");
        stage.Run.Scenes.Current!.SpawnPrefab("props/torch");

        files["prefabs/props/torch.prefab"] = Torch.Replace("\"range\": 6", "\"range\": 2");
        Assert.True(stage.Content.Data.Reload(new StringWriter()));
        stage.Run.Ticks(1);

        Assert.Equal([2f, 2f], stage.All("flame").Select(flame => stage.World.Get<PointLight>(flame).Range));
    }

    [Theory]
    [InlineData("", "prefabs/bad.prefab:1: this prefab has no entity, and it needs one at its top")]
    [InlineData("\"a\": {},\n\"b\": {}", "prefabs/bad.prefab:3: a prefab has one entity at its top, and this one has 2. Put them under one, as its children")]
    [InlineData("\"a\": { \"scene\": \"hall\" }", "prefabs/bad.prefab:2: a scene places the scene hall, and a prefab can only place prefabs")]
    [InlineData("\"a\": { \"prefab\": \"bad\" }", "prefabs/bad.prefab:2: a prefab places bad.prefab inside itself (bad.prefab > bad.prefab), which would never end")]
    public void A_prefab_with_a_mistake_says_so_in_its_own_file(string entities, string mistake)
    {
        var files = Room(""" "a": { "prefab": "bad" } """);
        files["scenes/hall.scene"] = Entities(string.Empty);
        files["prefabs/bad.prefab"] = Entities(entities);

        Assert.Equal([mistake], SceneStage.Mistakes(files));
    }

    [Theory]
    [InlineData("\"scene\": \"props/torch\"", "scenes/room.scene:2: thing scene props/torch is a prefab, prefabs/props/torch.prefab, and not a scene.")]
    [InlineData("\"scene\": \"props/torch.prefab\"", "scenes/room.scene:2: thing scene props/torch.prefab is a prefab. Place it with prefab, and no extension")]
    [InlineData("\"prefab\": \"hall\"", "scenes/room.scene:2: thing prefab hall is a scene, scenes/hall.scene, and not a prefab.")]
    [InlineData("\"prefab\": 3", "scenes/room.scene:2: thing prefab must be text, the name of a prefab to place")]
    [InlineData("\"prefab\": \"props/torch\", \"scene\": \"hall\"", "scenes/room.scene:2: thing has both a scene and a prefab, and an entity can only place one")]
    public void Placing_one_as_the_other_is_a_mistake(string placing, string mistake)
    {
        var files = Room($"\"thing\": {{ {placing} }}");
        files["scenes/hall.scene"] = Entities(string.Empty);

        Assert.Equal([mistake], SceneStage.Mistakes(files));
    }

    [Fact]
    public void A_game_can_not_go_to_a_prefab()
    {
        using var stage = new SceneStage(Room(string.Empty));

        Assert.Equal(
            ["props/torch is a prefab, prefabs/props/torch.prefab, and not a scene."],
            Assert.Throws<ContentException>(() => stage.Run.Scenes.Go("props/torch")).Problems);
        Assert.StartsWith(
            "props/torch.prefab is a prefab and not a scene. Place it with SpawnPrefab(\"props/torch\").",
            Assert.Throws<ArgumentException>(() => stage.Run.Scenes.Go("props/torch.prefab")).Message);
    }

    [Fact]
    public void A_check_reads_every_prefab_whether_or_not_one_is_placed()
    {
        var files = Room(string.Empty);
        var (code, output, _) = ContentCheckTests.Check<Empty>(files);
        Assert.Equal((0, "No mistakes in prefabs, scenes."), (code, Assert.Single(output)));

        files["prefabs/axe.prefab"] = Entities(""" "axe": { "tga": 1 } """);
        (code, output, _) = ContentCheckTests.Check<Empty>(files);
        Assert.Equal((1, "prefabs/axe.prefab:2: axe tga is not a component scene files can write"), (code, Assert.Single(output)));
    }

    private sealed class Empty(Content content) : IGame
    {
        public void Load() => _ = content;

        public void Update(GameTime time)
        {
        }
    }
}
