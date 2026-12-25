using System.Numerics;
using System.Text.Json.Nodes;
using Super.Testing;

namespace Super.Tests;

public class AssetFieldTests
{
    private sealed record Shot(string Id, SoundRef Sound, Vector2 Spread, AmbienceRef? Around = null);

    private static MemoryContent Files(string shot)
    {
        var files = new MemoryContent { ["cave.ambience.json"] = """{ "layers": [{ "file": "a.wav" }] }""", ["shots/arrow.json"] = shot };
        files.Add("a.wav", Audio.SteadyWav.Make(0.1));
        return files;
    }

    private static IReadOnlyList<string> Mistakes(string fields) =>
        Assert.Throws<ContentException>(() => new Content(Files($"{{ \"id\": \"arrow\", {fields} }}")).LoadAll<Shot>("shots")).Problems;

    [Fact]
    public void A_sound_an_ambience_and_a_flat_vector_can_be_in_a_record()
    {
        var content = new Content(Files("""{ "id": "arrow", "sound": "a.wav", "spread": [1, 2.5], "around": "cave.ambience.json" }"""));

        var shot = content.LoadAll<Shot>("shots")["arrow"];

        Assert.Equal(new Shot("arrow", content.Sounds.Sound("a.wav"), new Vector2(1f, 2.5f), content.Sounds.Ambience("cave.ambience.json")), shot);
    }

    [Fact]
    public void Each_is_checked_with_its_line()
    {
        Assert.Equal(
            ["shots/arrow.json:1: sound gone.wav isn't in the cooked content. Check the name, including its case and extension."],
            Mistakes("""
                "sound": "gone.wav", "spread": [1, 2]
                """));
        Assert.Equal(["shots/arrow.json:1: sound cave.ambience.json is a data, not a sound."], Mistakes("""
            "sound": "cave.ambience.json", "spread": [1, 2]
            """));
        Assert.Equal(["shots/arrow.json:1: spread must be a list of two numbers, such as [1, 2]"], Mistakes("""
            "sound": "a.wav", "spread": [1, 2, 3]
            """));
        Assert.Equal(["shots/arrow.json:1: sound must be text", "shots/arrow.json:1: spread is missing"], Mistakes("""
            "sound": 3
            """));
    }

    private sealed record Decal(TextureRef Picture);

    [Fact]
    public void The_schema_says_what_each_names()
    {
        var content = new Content(new MemoryContent());
        var fields = JsonNode.Parse(content.Data.SchemaText(typeof(Shot)))!["properties"]!;

        Assert.Equal("soundRef", fields["sound"]!["x-super"]!["kind"]!.GetValue<string>());
        Assert.Equal("ambienceRef", fields["around"]!["x-super"]!["kind"]!.GetValue<string>());
        Assert.Equal("vector", fields["spread"]!["x-super"]!["kind"]!.GetValue<string>());
        Assert.Equal((2, 2), (fields["spread"]!["minItems"]!.GetValue<int>(), fields["spread"]!["maxItems"]!.GetValue<int>()));
        var picture = JsonNode.Parse(content.Data.SchemaText(typeof(Decal)))!["properties"]!["picture"]!;
        Assert.Equal("textureRef", picture["x-super"]!["kind"]!.GetValue<string>());
    }

    [Fact]
    public void An_ambience_that_cant_be_read_is_said_with_the_record_that_names_it()
    {
        var files = Files("""{ "id": "arrow", "sound": "a.wav", "spread": [1, 2], "around": "cave.ambience.json" }""");
        files["cave.ambience.json"] = """{ "layers": [{ "file": "none.wav" }] }""";

        var (code, output, _) = ContentCheckTests.Check<Range>(files);

        string problem = Assert.Single(output);
        Assert.StartsWith("shots/arrow.json: cave.ambience.json: ", problem);
        Assert.Contains("none.wav", problem);
        Assert.DoesNotContain("Exception", problem);
        Assert.Equal(1, code);
    }

    private sealed class Range(Content content) : IGame
    {
        public void Load() => content.LoadAll<Shot>("shots");

        public void Update(GameTime time)
        {
        }
    }
}
