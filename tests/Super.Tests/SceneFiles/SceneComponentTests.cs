using System.Numerics;
using System.Text.Json.Nodes;
using Rendition;
using Super.Testing;

namespace Super.Tests.SceneFiles;

public class SceneComponentTests
{
    private const float Close = 1e-5f;

    /// <summary>Reads one component of Super's own, or of these tests.</summary>
    private static T Read<T>(string name, string json)
        where T : struct
    {
        var files = new MemoryContent { ["scenes/room.scene"] = $"{{ \"entities\": {{ \"thing\": {{ \"tag\": \"thing\", \"{name}\": {json} }} }} }}" };
        using var stage = new SceneStage(files);
        stage.Open("room");
        return stage.World.Get<T>(stage["thing"]);
    }

    [SceneComponent]
    private readonly record struct Spawner(int Count, float Every = 2.5f, string? Of = null, Vector3 Aim = default)
    {
        public bool On { get; init; } = true;

        public int Twice => Count * 2;
    }

    [SceneComponent]
    private struct Health
    {
        public int Value;
        public int Most;

        public Health()
        {
            Value = 10;
            Most = 20;
        }
    }

    [SceneComponent]
    private struct Plain
    {
        public int Count { get; set; }

        public float Speed { get; set; }
    }

    [SceneComponent]
    private readonly record struct Handled(int Count, Action? WhenDone = null, LightCookie? Cookie = null);

    [Fact]
    public void A_record_structs_defaults_and_initialisers_hold_for_what_the_file_leaves_out()
    {
        Assert.Equal(new Spawner(3), Read<Spawner>("spawner", """{ "count": 3 }"""));
        Assert.Equal(
            new Spawner(3, 1f, "goblin", Vector3.UnitY) { On = false },
            Read<Spawner>("spawner", """{ "count": 3, "every": 1, "of": "goblin", "aim": [0, 1, 0], "on": false }"""));
        Assert.Equal(["scenes/room.scene:2: thing spawner.count is missing"], SceneStage.Mistakes("""{ "spawner": {} }"""));
        Assert.Equal(["scenes/room.scene:2: thing spawner.count must be a number"], SceneStage.Mistakes("""{ "spawner": { "count": null } }"""));
    }

    [Fact]
    public void A_struct_starts_as_its_own_constructor_leaves_it()
    {
        var health = Read<Health>("health", "3");
        Assert.Equal((3, 20), (health.Value, health.Most));

        var plain = Read<Plain>("plain", """{ "speed": 4 }""");
        Assert.Equal((0, 4f), (plain.Count, plain.Speed));
    }

    [Fact]
    public void A_field_no_file_can_write_keeps_its_default_and_is_no_field_there()
    {
        Assert.Equal(new Handled(2), Read<Handled>("handled", """{ "count": 2 }"""));
        Assert.Equal(["scenes/room.scene:2: thing handled.cookie is not a field of Handled"], SceneStage.Mistakes("""{ "handled": { "count": 2, "cookie": "bars" } }"""));
    }

    [Fact]
    public void Angles_are_in_degrees()
    {
        var camera = Read<Camera>("camera", """{ "position": [0, 1, 5], "target": [0, 1, 0], "fieldOfView": 60, "shift": [0.5, 0] }""");
        Assert.Equal(MathF.PI / 3f, camera.FieldOfView, Close);
        Assert.Equal(new Vector2(0.5f, 0f), camera.Shift);

        var spot = Read<SpotLight>("spotLight", """{ "color": [1, 1, 1], "range": 8, "innerAngle": 30, "outerAngle": 45 }""");
        Assert.Equal((MathF.PI / 6f, MathF.PI / 4f), (spot.InnerAngle, spot.OuterAngle));
        Assert.True(spot.Shadows);
    }

    [Fact]
    public void An_angle_left_out_is_the_one_code_gets()
    {
        Assert.Equal(new Camera(Vector3.Zero, Vector3.UnitZ), Read<Camera>("camera", """{ "position": [0, 0, 0], "target": [0, 0, 1] }"""));
        Assert.Equal(new Shadows(20f), Read<Shadows>("shadows", """{ "radius": 20 }"""));
    }

    [Fact]
    public void The_look_of_a_scene_can_be_in_its_file()
    {
        var sky = Read<Sky>("sky", """{ "settings": { "turbidity": 2.5, "starRotation": 90, "fog": { "density": 0.01 }, "clouds": { "coverage": 0.4, "wind": [8, 3] } } }""").Settings;
        Assert.Equal((2.5f, MathF.PI / 2f), (sky.Turbidity, sky.StarRotation));
        Assert.Equal(new FogSettings(0.01f), sky.Fog);
        Assert.Equal(new CloudSettings { Coverage = 0.4f, Wind = new Vector2(8f, 3f) }, sky.Clouds);

        var finish = Read<Finish>("finish", """{ "settings": { "exposure": 1.2, "tonemapper": "aces" } }""").Settings;
        Assert.Equal((1.2f, Tonemapper.Aces), (finish.Exposure, finish.Tonemapper));

        Assert.Equal(new Grass(), Read<Grass>("grass", "{}"));
        Assert.Equal(
            new FogVolume(FogShape.Cone, new FogVolumeSettings(0.2f) { Noise = 0.5f }),
            Read<FogVolume>("fogVolume", """{ "shape": "cone", "settings": { "density": 0.2, "noise": 0.5 } }"""));
    }

    [Fact]
    public void Every_component_of_Super_that_files_can_write_reads_and_has_a_schema()
    {
        // Each gets the fields its own schema says it must have, so one whose schema and reading differ fails here.
        var files = new MemoryContent { ["cap.ambience.json"] = """{ "layers": [{ "file": "a.wav" }] }""" };
        files.AddModel("a.glb");
        files.Add("a.wav", Audio.SteadyWav.Make(0.1));
        files["cook.json"] = """{ "rules": [{ "match": "*.material.*", "material": { "size": 16 } }] }""";
        files["plain.material.cs"] = "using Super.Materials; public sealed class Plain : MaterialGraph { public override Material Build() => new Material(); }";
        files["effects/a.json"] = """{ "emitters": [{ "count": 1, "lifetime": 1 }] }""";
        files["scenes/none.scene"] = """{ "entities": {} }""";
        // A rig needs a model's real bytes, which memory content can't hold.
        var withRig = new RigFieldTests.WithModels(files) { ["knight.glb"] = RigFieldTests.Model(TestRigSkeleton: true) };
        var schema = JsonNode.Parse(SceneSchema.Text(new Content(withRig).Data.Scenes.Components, []))!["$defs"]!["components"]!.AsObject();
        var components = new JsonObject();
        foreach (var (name, written) in schema)
        {
            // A zone's schema can't say "a size or a radius", nor an animated one which clips its rig has, so the least
            // of each that reads is written out.
            components[name] = name switch
            {
                "ambienceZone" => JsonNode.Parse("""{ "radius": 1 }"""),
                "animated" => JsonNode.Parse("""{ "rig": "knight.glb", "clip": "idle" }"""),
                _ => Least(written!["anyOf"]?[1] ?? written!),
            };
        }

        files["scenes/all.scene"] = new JsonObject { ["entities"] = new JsonObject { ["all"] = components } }.ToJsonString();
        var content = new Content(withRig);
        var tree = content.Data.Scenes.Get("all");

        Assert.Equal(
            [
                "alwaysDrawn", "ambience", "ambienceZone", "ambientOcclusion", "animated", "areaLight", "bakedLighting", "bakedPiece", "burst", "byHand", "camera", "decal", "drawsTo", "emitter", "finish", "flicker", "fogVolume", "following", "ghost", "grass", "hidden",
                "layers", "lightProbes", "mirrorPlane", "model", "onRig", "outlines", "parent", "pointLight", "puddles", "reflectionCapture", "reverbZone",
                "scopedTo", "screenBounce", "shadows", "sky", "sound", "spotLight", "static", "studioSubject", "sun", "swim", "transform", "tweened", "underwater", "wind",
            ],
            schema.Select(component => component.Key));
        // And each is written so that it reads as the same again.
        var options = SceneJson.Options(content.Data.Options, _ => default, content, _ => null);
        // An animator and a camera rig are made for each copy of the scene, so the file holds no value for them.
        Type[] madeForEachCopy = [typeof(Animated), typeof(OnRig)];
        Assert.All(tree.Entities[0].Components.Values, component =>
        {
            if (madeForEachCopy.Contains(component!.Type.Type))
            {
                Assert.Null(component.Value);
                return;
            }

            Assert.Equal(component.Type.Type, component.Value!.GetType());
            var written = new SceneWriter(options).Write(component.Type, component.Value, (field, why) => Assert.Fail($"{field} {why}"));
            object again = new SingleComponent(content, options).Make(written, component.Type);
            if (component.Value is Following or DrawsTo)
            {
                // A spline and a picture are each one of a kind, so what comes back is another that writes the same.
                Assert.Equal(written.ToJsonString(), new SceneWriter(options).Write(component.Type, again, (field, why) => Assert.Fail($"{field} {why}")).ToJsonString());
            }
            else
            {
                Assert.Equal(component.Value, again);
            }
        });
    }

    /// <summary>The least a schema allows: an object with only the fields it must have.</summary>
    private static JsonNode Least(JsonNode schema)
    {
        if (schema["enum"] is JsonArray names)
        {
            return names[0]!.DeepClone();
        }

        string type = schema["type"] is JsonArray several ? several[0]!.GetValue<string>() : schema["type"]!.GetValue<string>();
        switch (type)
        {
            case "object" when (schema["x-super"]?["kind"]?.GetValue<string>()) is "spline":
                // Its schema can't say "points or knots", so the least one that reads is written out.
                return JsonNode.Parse("""{ "points": [[0, 0, 0], [1, 0, 0]] }""")!;
            case "object":
                var made = new JsonObject();
                foreach (var name in schema["required"]?.AsArray() ?? [])
                {
                    made[name!.GetValue<string>()] = Least(schema["properties"]![name.GetValue<string>()]!);
                }

                return made;
            case "array":
                return new JsonArray([.. Enumerable.Range(1, schema["minItems"]?.GetValue<int>() ?? 0).Select(number => (JsonNode)number)]);
            case "string":
                return schema["x-super"]?["kind"]?.GetValue<string>() switch
                {
                    "modelRef" => "a.glb",
                    "soundRef" => "a.wav",
                    "ambienceRef" => "cap.ambience.json",
                    "effect" => "effects/a.json",
                    "surface" => "plain.material.cs",
                    _ => "text",
                };
            default:
                return type == "boolean" ? true : 1;
        }
    }

    // These would each stop every scene of a game that marked them, so they have no mark and are handed over instead.
    private struct Scene;

    private struct Children;

    private record struct Boxed<T>(T Value);

    private record struct Turned(LightCookie By);

    private static class Other
    {
        public record struct Spawner;
    }

    [Theory]
    [InlineData(typeof(Scene), "Scene can't be a scene component, because scene means something else in a scene file. Give the struct another name.")]
    [InlineData(typeof(Children), "Children can't be a scene component, because children means something else in a scene file. Give the struct another name.")]
    [InlineData(typeof(Boxed<>), "Boxed can't be a scene component, because it's generic, so a file couldn't say which type it's of.")]
    public void A_struct_no_file_could_name_is_a_mistake_in_code(Type type, string expected) =>
        Assert.Equal(expected, Assert.Throws<InvalidOperationException>(() => new SceneComponentTypes([(type, type)])).Message);

    [Fact]
    public void Two_structs_with_one_name_are_a_mistake_in_code()
    {
        var error = Assert.Throws<InvalidOperationException>(() => new SceneComponentTypes([(typeof(Other.Spawner), typeof(Other.Spawner)), (typeof(Spawner), typeof(Spawner))]));

        Assert.Equal(
            "Super.Tests.SceneFiles.SceneComponentTests+Spawner and Super.Tests.SceneFiles.SceneComponentTests+Other+Spawner would both be spawner in a scene file. Give one of the structs another name.",
            error.Message);
    }

    [Fact]
    public void A_field_that_must_be_there_but_no_file_can_write_is_a_mistake_in_code()
    {
        var components = new Content(new MemoryContent()).Data.Scenes.Components;

        var error = Assert.Throws<InvalidOperationException>(() => components.RequireValid(new SceneComponentType("turned", typeof(Turned), typeof(Turned))));

        Assert.Equal("Turned.by is a LightCookie, which a scene file can't write. Give it a default, or leave the component to code.", error.Message);
    }

    // Not marked as a component, since the one schema for every component of this assembly would refuse it too.
    [System.Text.Json.Serialization.JsonConverter(typeof(OwnWay))]
    internal record struct Converted(int Value);

    private sealed class OwnWay : System.Text.Json.Serialization.JsonConverter<Converted>
    {
        public override Converted Read(ref System.Text.Json.Utf8JsonReader reader, Type typeToConvert, System.Text.Json.JsonSerializerOptions options) => new(reader.GetInt32());

        public override void Write(System.Text.Json.Utf8JsonWriter writer, Converted value, System.Text.Json.JsonSerializerOptions options) => writer.WriteNumberValue(value.Value);
    }

    [Fact]
    public void A_component_with_a_converter_of_its_own_is_refused_as_a_mistake_in_code()
    {
        using var stage = new SceneStage(new MemoryContent());
        var components = stage.Content.Data.Scenes.Components;

        var error = Assert.Throws<InvalidOperationException>(() => components.RequireValid(new SceneComponentType("converted", typeof(Converted), typeof(Converted))));

        Assert.StartsWith("Converted has a JsonConverter of its own, which a scene component can't have.", error.Message);
    }
}
