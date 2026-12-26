using System.Numerics;
using System.Text.Json.Nodes;
using Rendition;
using Super.Testing;

namespace Super.Tests.SceneFiles;

public class SceneWriterTests
{
    [SceneComponent]
    private readonly record struct Bare(int Count, float? Every = 2.5f, string Of = "goblin")
    {
        public bool On { get; init; } = true;

        public int Twice => Count * 2;
    }

    [SceneComponent]
    private struct Full()
    {
        public int Value = 10;
        public Vector2 Size = Vector2.One;
    }

    private static readonly Content Files = new(new MemoryContent());

    private static JsonObject Write(object component, List<string>? leftOut = null)
    {
        var components = Files.Data.Scenes.Components;
        components.Game = typeof(SceneWriterTests).Assembly;
        var type = components.Types.All.Single(type => type.Type == component.GetType());
        return new SceneWriter(SceneJson.Options(Files.Data.Options, _ => default, Files, _ => null))
            .Write(type, component, (field, why) => leftOut?.Add($"{field} {why}"));
    }

    private static void Writes(string expected, object component)
    {
        var written = Write(component);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), written), $"Expected {expected}, got {written.ToJsonString()}");
    }

    [Fact]
    public void Leaves_out_what_a_file_would_not_have_to_say()
    {
        Assert.Equal(2, new Bare(1).Twice);
        Writes("""{ "count": 0 }""", new Bare(0));
        Writes("""{ "count": 3, "every": null, "of": "orc", "on": false }""", new Bare(3, null, "orc") { On = false });
        Writes("{}", new Full());
        Writes("""{ "value": 0 }""", new Full { Value = 0 });
        Writes("""{ "settings": {} }""", new Sky(new SkySettings()));
        Writes("""{ "settings": { "starRotation": 90, "fog": { "density": 0.01 } } }""", new Sky(new SkySettings { StarRotation = MathF.PI / 2f, Fog = new FogSettings(0.01f) }));
        Writes("""{ "position": [0, 1, 0] }""", Transform.At(Vector3.UnitY));
    }

    [Fact]
    public void Leaves_out_a_number_that_is_not_one_and_says_so()
    {
        var leftOut = new List<string>();

        var written = Write(new Full { Size = new Vector2(float.NaN, 1f), Value = 3 }, leftOut);

        Assert.Equal("""{"value":3}""", written.ToJsonString());
        Assert.StartsWith("size ", Assert.Single(leftOut));
        Assert.Throws<NotSupportedException>(() => Write(new Camera(new Vector3(float.PositiveInfinity, 0f, 0f), Vector3.Zero)));
    }
}
