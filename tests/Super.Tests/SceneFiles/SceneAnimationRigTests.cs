using System.Numerics;
using System.Text.Json.Nodes;
using Super.Testing;

namespace Super.Tests.SceneFiles;

/// <summary>Animated entities and camera rigs written in a scene file.</summary>
public class SceneAnimationRigTests
{
    private const int Precision = 3;

    /// <summary>A room of these entities, with a knight whose rig has the one clip <c>idle</c>, a second long.</summary>
    private static RigFieldTests.WithModels Files(string entities) =>
        new(new MemoryContent { ["scenes/room.scene"] = $"{{ \"entities\": {entities} }}" }) { ["knight.glb"] = RigFieldTests.Model(TestRigSkeleton: true) };

    private static SceneStage Room(string entities)
    {
        var stage = new SceneStage(Files(entities));
        stage.Open("room");
        return stage;
    }

    private static string Mistake(string entities)
    {
        using var stage = new SceneStage(Files(entities));
        return Assert.Single(Assert.Throws<ContentException>(() => stage.Run.Scenes.Go("room")).Problems);
    }

    private static CameraRig Rig(string rig)
    {
        using var stage = Room($"{{ \"camera\": {{ \"tag\": \"camera\", \"onRig\": {{ \"rig\": {rig} }} }} }}");
        return stage.World.Get<OnRig>(stage["camera"]).Rig;
    }

    [Fact]
    public void A_file_fox_plays_its_clip()
    {
        using var stage = Room("""{ "knight": { "tag": "knight", "animated": { "rig": "knight.glb", "clip": "idle", "speed": 2 } } }""");
        var animator = stage.World.Get<Animated>(stage["knight"]).Value;
        Assert.Same(stage.Content.Rig("knight.glb"), animator.Rig);
        float started = animator.Phase;

        stage.Run.Ticks(6);

        // Six ticks at thirty a second are a fifth of a second, and a second-long clip at double speed is 0.4 round by then.
        Assert.Equal(0.4f, animator.Phase - started, Precision);
    }

    [Fact]
    public void Each_copy_of_a_file_has_an_animator_and_a_camera_rig_of_its_own()
    {
        using var stage = new SceneStage(Files("""{ "knight": { "tag": "knight", "animated": { "rig": "knight.glb", "clip": "idle" }, "onRig": { "rig": { "kind": "orbit" } } } }"""));
        stage.Open(scene =>
        {
            scene.Spawn("room", Transform.Identity);
            scene.Spawn("room", Transform.Identity);
        });

        var knights = stage.All("knight");
        Assert.Equal(2, knights.Count);
        Assert.NotSame(stage.World.Get<Animated>(knights[0]).Value, stage.World.Get<Animated>(knights[1]).Value);
        Assert.NotSame(stage.World.Get<OnRig>(knights[0]).Rig, stage.World.Get<OnRig>(knights[1]).Rig);
    }

    [Fact]
    public void A_clip_the_rig_does_not_have_is_a_mistake_that_lists_its_clips()
    {
        Assert.Equal(
            "scenes/room.scene:1: knight animated: the rig has no clip run. It has: idle",
            Mistake("""{ "knight": { "animated": { "rig": "knight.glb", "clip": "run" } } }"""));
    }

    [Fact]
    public void A_file_follow_camera_tracks_the_entity_at_its_path()
    {
        using var stage = Room("""
            {
              "yard": { "children": { "player": { "tag": "player", "transform": { "position": [10, 0, 0] } } } },
              "camera": { "tag": "camera", "onRig": { "rig": { "kind": "follow", "offset": [0, 5, 8], "lag": 0 }, "target": "yard/player" } }
            }
            """);
        var rig = stage.World.Get<OnRig>(stage["camera"]).Rig;

        stage.Run.Ticks(2);
        Assert.Equal(new Vector3(10f, 5f, 8f), rig.Current.Position);

        stage.World.Add(stage["player"], Transform.At(new Vector3(-4f, 0f, 2f)));
        stage.Run.Ticks(2);

        Assert.Equal(new Vector3(-4f, 5f, 10f), rig.Current.Position);
        Assert.Equal(new Vector3(-4f, 0f, 2f), rig.Current.Target);
    }

    [Fact]
    public void A_rigs_angles_are_in_degrees_and_what_is_left_out_keeps_the_rigs_own_default()
    {
        var orbit = Assert.IsType<OrbitCamera>(Rig("""{ "kind": "orbit", "yaw": 90, "pitch": 30, "distance": 4, "keepsRealTime": true }"""));

        Assert.Equal(MathF.PI / 2f, orbit.Yaw, Precision);
        Assert.Equal(MathF.PI / 6f, orbit.Pitch, Precision);
        Assert.Equal((4f, true), (orbit.Distance, orbit.KeepsRealTime));
        Assert.Equal(new OrbitCamera().FieldOfView, orbit.FieldOfView);
    }

    [Theory]
    [InlineData("boom", typeof(BoomCamera))]
    [InlineData("firstPerson", typeof(FirstPersonCamera))]
    [InlineData("orbit", typeof(OrbitCamera))]
    [InlineData("follow", typeof(FollowCamera))]
    [InlineData("topDown", typeof(TopDownCamera))]
    [InlineData("isometric", typeof(IsometricCamera))]
    [InlineData("fly", typeof(FlyCamera))]
    public void Each_kind_is_its_rig(string kind, Type rig) => Assert.IsType(rig, Rig($"{{ \"kind\": \"{kind}\" }}"));

    [Fact]
    public void An_unknown_rig_kind_lists_the_kinds()
    {
        string mistake = Mistake("""{ "camera": { "onRig": { "rig": { "kind": "chase" } } } }""");

        Assert.Contains("There's no rig of the kind chase. The kinds are boom, firstPerson, orbit, follow, topDown, isometric, fly.", mistake);
        Assert.Contains("A rig must say its kind", Mistake("""{ "camera": { "onRig": { "rig": { "lag": 1 } } } }"""));
    }

    [Fact]
    public void A_property_the_rig_does_not_have_lists_what_it_has()
    {
        string mistake = Mistake("""{ "camera": { "onRig": { "rig": { "kind": "follow", "distance": 6 } } } }""");

        Assert.Contains("A follow rig has no distance. It has: offset, lag, fieldOfView, wideAs, layers, keepsRealTime.", mistake);
    }

    [Fact]
    public void The_schema_lists_the_kinds_of_rig()
    {
        var content = new Content(new MemoryContent { ["scenes/none.scene"] = """{ "entities": {} }""" });
        var onRig = JsonNode.Parse(SceneSchema.Text(content.Data.Scenes.Components, []))!["$defs"]!["components"]!["onRig"]!;
        var rig = (onRig["anyOf"]?[1] ?? onRig)["properties"]!["rig"]!;

        Assert.Equal(["boom", "firstPerson", "orbit", "follow", "topDown", "isometric", "fly"], rig["properties"]!["kind"]!["enum"]!.AsArray().Select(kind => kind!.GetValue<string>()));
        Assert.Equal("number", rig["properties"]!["lag"]!["type"]!.GetValue<string>());
    }
}
