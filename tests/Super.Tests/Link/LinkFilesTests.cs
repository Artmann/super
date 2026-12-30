using System.Numerics;
using System.Text.Json;
using Super.Testing;
using Super.Tests.SceneFiles;

namespace Super.Tests.Link;

[Collection(LinkCollection.Name)]
[Trait("Speed", "Slow")]
public class LinkFilesTests
{
    private const string Yard = "scenes/yard.scene";
    private const string Torch = "prefabs/torch.prefab";

    /// <summary>A yard with a door this far along x.</summary>
    private static string DoorAt(int x) => Scene($"\"door\": {{ \"tag\": \"door\", \"transform\": {{ \"position\": [{x}, 0, 0] }} }}");

    private static string Scene(string entities) => $"{{ \"entities\": {{ {entities} }} }}";

    /// <summary>A game in the yard, paused or not, and a program that called it.</summary>
    private static (LinkStage Stage, LinkProgram Program) Open(MemoryContent files, bool paused = true)
    {
        var stage = new LinkStage(files);
        stage.Scenes.Go("yard");
        stage.Host.Tick();
        var program = stage.Call();
        program.Until("playing");
        if (paused)
        {
            Ask(program, "pause");
        }

        return (stage, program);
    }

    private static string Ask(LinkProgram program, string request)
    {
        program.Send(request);
        return program.Until("ok", "refused")[^1];
    }

    /// <summary>Sends files, each a path and its text, and gives the first word of the answer.</summary>
    private static string Send(LinkProgram program, params (string Path, string Text)[] files) => Answer(program, files).Split(' ')[0];

    private static string Answer(LinkProgram program, params (string Path, string Text)[] files) =>
        Ask(program, $"files {JsonSerializer.Serialize(files.ToDictionary(file => file.Path, file => file.Text))}");

    /// <summary>Reads the content again, as after a cook, and plays the tick that takes it in.</summary>
    private static void Reload(LinkStage stage)
    {
        Assert.True(stage.Host.Content.Data.Reload(new StringWriter()));
        stage.Host.Tick();
    }

    private static Entity Find(LinkStage stage, string path) => stage.Scenes.Current!.Find(path) ?? throw new InvalidOperationException($"There's no {path}.");

    private static float DoorOf(LinkStage stage) => stage.World.Get<Transform>(Find(stage, "door")).Position.X;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Changes_adds_and_takes_away_what_the_file_does_also_while_paused(bool paused)
    {
        var (stage, program) = Open(new() { [Yard] = Scene("""
            "door": { "tag": "door", "transform": { "position": [1, 0, 0] } }, "enemy": { "transform": { "position": [1, 0, 0] } }, "crate": { "tag": "crate" }
            """) }, paused);
        using var _ = stage;
        var door = Find(stage, "door");
        var enemy = Find(stage, "enemy");
        var crate = Find(stage, "crate");
        // It has walked since the scene was built.
        stage.World.Get<Transform>(enemy).Position = new Vector3(5f, 0f, 0f);
        long tick = stage.Host.Time.Tick;

        Assert.Equal("ok", Send(program, (Yard, Scene("""
            "door": { "tag": "door", "transform": { "position": [2, 0, 0] } }, "enemy": { "transform": { "position": [1, 0, 0] } }, "barrel": { "tag": "barrel" }
            """))));

        Assert.Equal(door, Find(stage, "door"));
        Assert.Equal(2f, DoorOf(stage));
        Assert.Equal(new Vector3(5f, 0f, 0f), stage.World.Get<Transform>(enemy).Position);
        Assert.Equal("barrel", stage.World.Get<Tag>(Find(stage, "barrel")).Value);
        Assert.False(stage.World.IsAlive(crate));
        Assert.Equal(paused, stage.Host.Time.Tick == tick);
    }

    [Fact]
    public void Tells_a_program_that_watches_of_the_change_while_paused()
    {
        var (stage, program) = Open(new() { [Yard] = DoorAt(1) });
        using var _ = stage;
        program.Send("watch entities");
        program.Until("tick");

        program.Send($"files {JsonSerializer.Serialize(new Dictionary<string, string> { [Yard] = DoorAt(7) })}");

        Assert.Contains(program.Until("tick"), line => line.StartsWith($"set {LinkLines.Id(Find(stage, "door"))} transform {{\"position\":[7,0,0]", StringComparison.Ordinal));
    }

    [Fact]
    public void Takes_a_new_prefab_with_the_scene_that_places_it_and_follows_every_copy()
    {
        var (stage, program) = Open(new() { [Yard] = Scene("") });
        using var _ = stage;

        Assert.Equal("ok", Send(program,
            (Yard, Scene("\"left\": { \"prefab\": \"torch\" }, \"right\": { \"prefab\": \"torch\" }")),
            (Torch, Scene("\"torch\": { \"tag\": \"first\" }"))));
        Assert.Equal("first", stage.World.Get<Tag>(Find(stage, "left")).Value);

        Assert.Equal("ok", Send(program, (Torch, Scene("\"torch\": { \"tag\": \"second\" }"))));
        Assert.Equal("second", stage.World.Get<Tag>(Find(stage, "left")).Value);
        Assert.Equal("second", stage.World.Get<Tag>(Find(stage, "right")).Value);
    }

    [Fact]
    public void Follows_what_code_placed_in_the_scene_and_to_outlive_it()
    {
        var (stage, program) = Open(new() { [Yard] = Scene(""), [Torch] = Scene("\"torch\": { \"tag\": \"first\" }") });
        using var _ = stage;
        var placed = stage.Scenes.Current!.SpawnPrefab("torch");
        var lasting = stage.Scenes.SpawnPrefab("torch");

        Assert.Equal("ok", Send(program, (Torch, Scene("\"torch\": { \"tag\": \"second\" }"))));

        Assert.Equal("second", stage.World.Get<Tag>(placed).Value);
        Assert.Equal("second", stage.World.Get<Tag>(lasting).Value);
    }

    [Fact]
    public void A_cook_of_an_older_text_changes_nothing_and_the_newest_ends_the_wait()
    {
        var files = new MemoryContent { [Yard] = DoorAt(1) };
        var (stage, program) = Open(files, paused: false);
        using var _ = stage;
        Send(program, (Yard, DoorAt(2)));
        Send(program, (Yard, DoorAt(3)));

        // Something else was cooked, and the yard not yet.
        Reload(stage);
        Assert.Equal(3f, DoorOf(stage));
        files[Yard] = DoorAt(2);
        Reload(stage);
        Assert.Equal(3f, DoorOf(stage));
        files[Yard] = DoorAt(3);
        Reload(stage);
        Assert.Equal(3f, DoorOf(stage));

        // It has caught up, so an older text is now an edit like any other.
        files[Yard] = DoorAt(2);
        Reload(stage);
        Assert.Equal(2f, DoorOf(stage));
    }

    [Fact]
    public void An_undo_that_is_sent_is_not_changed_back_by_the_cook_of_what_it_undid()
    {
        var files = new MemoryContent { [Yard] = DoorAt(1) };
        var (stage, program) = Open(files, paused: false);
        using var _ = stage;
        Send(program, (Yard, DoorAt(2)));
        Send(program, (Yard, DoorAt(1)));

        files[Yard] = DoorAt(2);
        Reload(stage);
        Assert.Equal(1f, DoorOf(stage));

        // The undo is cooked as well, so what it undid is now an edit like any other.
        files[Yard] = DoorAt(1);
        Reload(stage);
        files[Yard] = DoorAt(2);
        Reload(stage);
        Assert.Equal(2f, DoorOf(stage));
    }

    [Fact]
    public void An_edit_from_elsewhere_wins_over_what_was_sent()
    {
        var files = new MemoryContent { [Yard] = DoorAt(1) };
        var (stage, program) = Open(files, paused: false);
        using var _ = stage;
        Send(program, (Yard, DoorAt(2)));

        files[Yard] = DoorAt(9);
        Reload(stage);

        Assert.Equal(9f, DoorOf(stage));
    }

    [Fact]
    public void A_new_file_is_kept_until_it_is_cooked_and_goes_when_it_is_deleted_after_that()
    {
        var files = new MemoryContent { [Yard] = DoorAt(1) };
        var (stage, program) = Open(files);
        using var _ = stage;
        string torch = Scene("\"torch\": { \"tag\": \"torch\" }");
        Send(program, (Torch, torch));

        Reload(stage);
        stage.Scenes.Current!.SpawnPrefab("torch");
        files[Torch] = torch;
        Reload(stage);
        files.Remove(Torch);
        Reload(stage);

        var gone = Assert.Throws<ContentException>(() => stage.Scenes.Current!.SpawnPrefab("torch"));
        Assert.Contains(Torch, gone.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_mistake_in_one_file_keeps_every_file_as_it_was()
    {
        var files = new MemoryContent { [Yard] = DoorAt(1), [Torch] = Scene("\"torch\": { \"tag\": \"first\" }") };
        var (stage, program) = Open(files);
        using var _ = stage;
        var torch = stage.Scenes.Current!.SpawnPrefab("torch");

        string answer = Answer(program, (Torch, Scene("\"torch\": { \"tag\": \"second\" }")), (Yard, Scene("\"door\": { \"tagg\": \"door\" }")));

        Assert.StartsWith("refused 2 ", answer, StringComparison.Ordinal);
        Assert.Contains("scenes/yard.scene:1", answer, StringComparison.Ordinal);
        Assert.Contains("tagg", answer, StringComparison.Ordinal);
        Assert.Equal(1f, DoorOf(stage));
        Assert.Equal("first", stage.World.Get<Tag>(torch).Value);
        Assert.False(stage.Host.Content.Data.Scenes.Wrong);

        // What was refused is out again, so the next one isn't held up by it.
        Assert.Equal("ok", Send(program, (Yard, DoorAt(2))));
        Assert.Equal(2f, DoorOf(stage));
        Assert.Equal("first", stage.World.Get<Tag>(torch).Value);
    }

    [Fact]
    public void A_mistake_in_a_scene_the_game_has_not_asked_for_is_refused_too()
    {
        var (stage, program) = Open(new() { [Yard] = DoorAt(1) });
        using var _ = stage;

        string answer = Answer(program, (Yard, DoorAt(2)), ("scenes/cellar.scene", Scene("\"stairs\": { \"tagg\": \"stairs\" }")));

        Assert.StartsWith("refused 2 ", answer, StringComparison.Ordinal);
        Assert.Contains("scenes/cellar.scene:1", answer, StringComparison.Ordinal);
        Assert.Equal(1f, DoorOf(stage));
    }

    [Fact]
    public void A_model_that_is_not_cooked_yet_is_refused_and_works_once_it_is()
    {
        var files = new MemoryContent { [Yard] = DoorAt(1) };
        var (stage, program) = Open(files);
        using var _ = stage;
        string yard = Scene("\"door\": { \"model\": \"door.glb\" }");

        string answer = Answer(program, (Yard, yard));
        Assert.StartsWith("refused 2 ", answer, StringComparison.Ordinal);
        Assert.Contains("door.glb", answer, StringComparison.Ordinal);

        files.AddModel("door.glb");
        Assert.Equal("ok", Send(program, (Yard, yard)));
        Assert.True(stage.World.Has<Model>(Find(stage, "door")));
    }

    [Fact]
    public void A_file_that_was_saved_with_a_mistake_is_put_right_by_what_is_sent()
    {
        var files = new MemoryContent { [Yard] = DoorAt(1) };
        var (stage, program) = Open(files);
        using var _ = stage;
        files[Yard] = Scene("\"door\": { \"tagg\": \"door\" }");
        Reload(stage);
        Assert.Equal(1f, DoorOf(stage));

        Assert.Equal("ok", Send(program, (Yard, DoorAt(4))));

        Assert.Equal(4f, DoorOf(stage));
    }

    [Theory]
    [InlineData("files", "files takes scenes and prefabs with their whole text")]
    [InlineData("files {}", "files takes scenes and prefabs with their whole text")]
    [InlineData("files [1]", "files takes scenes and prefabs with their whole text")]
    [InlineData("files {\"scenes/yard.scene\":{}}", "files takes scenes and prefabs with their whole text")]
    [InlineData("files {\"scenes/yard.scene\"", "this is not valid JSON: ")]
    [InlineData("files {\"items/axe.json\":\"{}\"}", "items/axe.json is not a scene or a prefab. Those are called such as scenes/yard.scene and prefabs/torch.prefab.")]
    [InlineData("files {\"scenes/yard.json\":\"{}\"}", "scenes/yard.json is not a scene or a prefab.")]
    [InlineData("files {\"scenes/yard.prefab\":\"{}\"}", "scenes/yard.prefab is not a scene or a prefab.")]
    [InlineData("files {\"scenes/yard.prefab.scene\":\"{}\"}", "scenes/yard.prefab.scene is not a scene or a prefab.")]
    public void Refuses_what_is_not_the_text_of_scenes(string request, string why)
    {
        var (stage, program) = Open(new() { [Yard] = DoorAt(1) });
        using var _ = stage;

        Assert.StartsWith($"refused 2 \"{why}", Ask(program, request), StringComparison.Ordinal);
        Assert.Equal(1f, DoorOf(stage));
    }

    [Fact]
    public void Says_of_an_entity_whether_its_scene_was_opened_or_placed_by_code()
    {
        var (stage, program) = Open(new() { [Yard] = DoorAt(1), [Torch] = Scene("\"torch\": { \"tag\": \"torch\" }") });
        using var _ = stage;
        var torch = stage.Scenes.Current!.SpawnPrefab("torch");
        program.Send("watch entities");
        var told = program.Until("tick");

        Assert.Contains($"spawn {LinkLines.Id(Find(stage, "door"))} yard door opened", told);
        Assert.Contains($"spawn {LinkLines.Id(torch)} torch.prefab torch placed", told);
    }
}
