using System.Numerics;
using Super.Testing;

namespace Super.Tests.SceneFiles;

/// <summary>A scene file spawned from <see cref="Scenes"/>, which belongs to no scene.</summary>
public class SceneLastingTests
{
    private const string Torch = """
        { "entities": { "torch": { "tag": "torch", "transform": { "position": [0, 1, 0] }, "children": { "flame": { "tag": "flame" } } } } }
        """;

    private const string Pair = """
        { "entities": { "left": { "tag": "left" }, "right": { "tag": "right" } } }
        """;

    private static MemoryContent Files() => new()
    {
        ["scenes/props/torch.scene"] = Torch,
        ["scenes/pair.scene"] = Pair,
        ["scenes/room.scene"] = """{ "entities": { "door": { "tag": "door" } } }""",
        ["scenes/yard.scene"] = """{ "entities": { "gate": { "tag": "gate" } } }""",
    };

    private static void Save(SceneStage stage, MemoryContent files, string path, string json)
    {
        files[path] = json;
        Assert.True(stage.Content.Data.Reload(new StringWriter()));
        stage.Run.Ticks(1);
    }

    [Fact]
    public void A_file_spawned_from_Scenes_outlives_Go()
    {
        using var stage = new SceneStage(Files());
        stage.Open("room");
        var torch = stage.Run.Scenes.Spawn("props/torch", Transform.At(new Vector3(5f, 0f, 0f)));
        var flame = stage["flame"];

        stage.Open("yard");

        Assert.Empty(stage.All("door"));
        Assert.Single(stage.All("gate"));
        Assert.True(stage.World.IsAlive(torch));
        Assert.True(stage.World.IsAlive(flame));
        Assert.Equal(new Vector3(5f, 1f, 0f), stage.World.Get<Transform>(torch).Position);
    }

    [Fact]
    public void It_outlives_Rebuild_and_is_there_before_any_scene_is()
    {
        using var stage = new SceneStage(Files());
        var pair = stage.Run.Scenes.Spawn("pair");
        stage.Open("room");
        var door = stage["door"];

        stage.Run.Scenes.Rebuild();
        stage.Run.Ticks(1);

        Assert.False(stage.World.IsAlive(door));
        Assert.True(stage.World.IsAlive(pair));
        Assert.Equal(pair, stage.World.Get<Parent>(stage["left"]).Value);
    }

    [Fact]
    public void It_still_follows_its_file_when_saved()
    {
        var files = Files();
        using var stage = new SceneStage(files);
        stage.Open("room");
        var torch = stage.Run.Scenes.Spawn("props/torch");
        stage.Open("yard");

        Save(stage, files, "scenes/props/torch.scene", """
            { "entities": { "torch": { "tag": "torch", "hidden": {}, "transform": { "position": [0, 1, 0] }, "children": { "ember": { "tag": "ember" } } } } }
            """);

        Assert.Equal(torch, stage["torch"]);
        Assert.True(stage.World.Has<Hidden>(torch));
        Assert.Empty(stage.All("flame"));
        Assert.Equal(torch, stage.World.Get<Parent>(stage["ember"]).Value);

        // What the save added belongs to no scene either.
        stage.Open("room");
        Assert.Single(stage.All("ember"));
    }

    [Fact]
    public void scene_Spawn_of_the_same_file_still_goes_with_the_scene()
    {
        using var stage = new SceneStage(Files());
        stage.Open("room");
        var lasting = stage.Run.Scenes.Spawn("props/torch");
        var passing = stage.Run.Scenes.Current!.Spawn("props/torch");

        stage.Open("yard");

        Assert.True(stage.World.IsAlive(lasting));
        Assert.False(stage.World.IsAlive(passing));
        Assert.Equal(lasting, stage["torch"]);
    }

    [Fact]
    public void A_scenes_own_copy_still_follows_its_file_and_stays_in_its_scene()
    {
        var files = Files();
        using var stage = new SceneStage(files);
        stage.Open("room");
        var passing = stage.Run.Scenes.Current!.Spawn("props/torch");

        Save(stage, files, "scenes/props/torch.scene", """
            { "entities": { "torch": { "tag": "torch", "children": { "ember": { "tag": "ember" } } } } }
            """);
        Assert.Single(stage.All("ember"));

        stage.Open("yard");

        Assert.False(stage.World.IsAlive(passing));
        Assert.Empty(stage.All("ember"));
    }
}
