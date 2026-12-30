using Super.Testing;

namespace Super.Tests.SceneFiles;

public class SceneCheckTests
{
    private sealed record Item(string Id);

    /// <summary>Goes to one of its scenes as it loads, and never to the others.</summary>
    private sealed class Dungeon(Content content, Scenes scenes) : IGame
    {
        public void Load()
        {
            scenes.Go("room");
            content.LoadAll<Item>("items");
        }

        public void Update(GameTime time) => throw new InvalidOperationException("A check plays no ticks.");
    }

    /// <summary>Has records of its own in a folder of the scenes folder.</summary>
    private sealed class Rooms(Content content) : IGame
    {
        public void Load() => content.LoadAll<Item>("scenes/rooms");

        public void Update(GameTime time)
        {
        }
    }

    private static MemoryContent Files(string room, string hall = """{ "entities": {} }""") => new()
    {
        ["items/axe.json"] = """{ "id": "axe" }""",
        ["scenes/room.scene"] = room,
        ["scenes/props/hall.scene"] = hall,
    };

    [Fact]
    public void Right_scenes_pass_and_are_among_what_was_checked()
    {
        var (code, output, errors) = ContentCheckTests.Check<Dungeon>(Files("""{ "entities": { "a": { "scene": "props/hall" } } }"""));

        Assert.Equal(0, code);
        Assert.Equal(["No mistakes in items, scenes."], output);
        Assert.Empty(errors);
    }

    [Fact]
    public void Every_scene_is_checked_whether_or_not_the_game_goes_to_it()
    {
        var (code, output, errors) = ContentCheckTests.Check<Dungeon>(Files(
            "{\n\"entities\": { \"a\": { \"tag\": 3, \"scene\": \"props/hall\" } } }",
            "{\n\"entities\": {\n\"b\": { \"model\": \"gone.glb\" },\n\"c\": { \"stored\": \"saw\" },\n\"d\": { \"scene\": \"props/hall\" } } }"));

        Assert.Equal(1, code);
        Assert.Equal(
            [
                "scenes/props/hall.scene:3: b model gone.glb isn't in the cooked content. Check the name, including its case and extension.",
                "scenes/props/hall.scene:5: d scene places props/hall inside itself (props/hall > props/hall), which would never end",
                "scenes/room.scene:2: a tag must be text",
                "scenes/props/hall.scene:4: c stored points at saw, but there is no Item called that",
            ],
            output.Order(Comparer<string>.Create((a, b) => a.Contains("saw").CompareTo(b.Contains("saw")))));
        Assert.Empty(errors);
    }

    [Fact]
    public void Records_in_a_folder_of_the_scenes_are_no_scenes()
    {
        var (code, output, _) = ContentCheckTests.Check<Rooms>(new MemoryContent
        {
            ["scenes/rooms/a.scene"] = """{ "id": "a" }""",
            ["scenes/room.scene"] = """{ "entities": { "a": { "tga": 1 } } }""",
        });

        Assert.Equal(1, code);
        Assert.Equal(["scenes/room.scene:1: a tga is not a component scene files can write"], output);
    }

    [Fact]
    public void A_component_that_throws_is_said_and_the_rest_is_still_checked()
    {
        var (code, output, errors) = ContentCheckTests.Check<Dungeon>(Files("""{ "entities": { "a": { "picky": 1 }, "b": { "tag": 3 } } }"""));

        Assert.Equal(1, code);
        Assert.Equal(["scenes/room.scene:1: a picky: InvalidOperationException: Never 1.", "scenes/room.scene:1: b tag must be text"], output);
        Assert.Empty(errors);
    }

    [SceneComponent]
    private record struct Stored(Ref<Item> Value);

    [SceneComponent]
    private readonly record struct Picky(int Value)
    {
        public int Value { get; } = Value == 1 ? throw new InvalidOperationException("Never 1.") : Value;
    }

    [Fact]
    public void A_check_writes_the_schema_only_for_a_game_with_scenes()
    {
        using var game = new LiveReloadTests.TempGame(dev: true);
        string schema = Path.Combine(game.Sources, ".schemas", "scenes.schema.json");

        ContentCheckTests.Check<LiveReloadTests.Armory>(game.Folder);
        Assert.False(File.Exists(schema));

        Directory.CreateDirectory(Path.Combine(game.Sources, "scenes"));
        ContentCheckTests.Check<LiveReloadTests.Armory>(game.Folder);
        Assert.Contains("\"pointLight\"", File.ReadAllText(schema));
    }
}
