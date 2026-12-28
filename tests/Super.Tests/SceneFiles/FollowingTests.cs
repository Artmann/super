using System.Numerics;
using Super.Testing;

namespace Super.Tests.SceneFiles;

public class FollowingTests
{
    /// <summary>Ten metres straight along x.</summary>
    private static readonly Spline Rail = Spline.Through([Vector3.Zero, new Vector3(5f, 0f, 0f), new Vector3(10f, 0f, 0f)]);

    private static SceneStage Stage(string entities = "") =>
        new(new MemoryContent { ["scenes/room.scene"] = $"{{ \"entities\": {{ {entities} }} }}" });

    /// <summary>Plays this many seconds of ticks.</summary>
    private static void Play(SceneStage stage, float seconds) => stage.Run.Ticks((long)MathF.Round(seconds * stage.Run.Time.TicksPerSecond));

    [Fact]
    public void Following_puts_the_entity_on_the_spline_and_faces_along_it_with_no_call_from_the_game()
    {
        using var stage = Stage();
        var cart = stage.World.Spawn(new Transform(new Vector3(0f, 9f, 0f), Quaternion.Identity, new Vector3(3f)), new Following(new SplineFollower(Rail, 2f)));

        Play(stage, 1f);

        var transform = stage.World.Get<Transform>(cart);
        Assert.Equal(2f, transform.Position.X, 1e-3f);
        Assert.Equal(0f, transform.Position.Y, 1e-3f);
        Assert.Equal(new Vector3(3f), transform.Scale);

        // It faces the way it goes: what a pose calls forward ends up along the rail.
        var pose = Rail.FrameAtDistance(2f);
        var ahead = Vector3.Normalize(Vector3.Cross(pose.Up, pose.Right));
        Assert.True(MathF.Abs(MathF.Abs(ahead.X) - 1f) < 1e-3f, $"The pose's forward is {ahead}.");
        Assert.Equal(pose.Rotation, transform.Rotation);
        Assert.NotEqual(Quaternion.Identity, transform.Rotation);
    }

    [Fact]
    public void It_keeps_its_own_facing_when_told_not_to_face()
    {
        using var stage = Stage();
        var tilted = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.5f);
        var cart = stage.World.Spawn(new Transform(Vector3.Zero, tilted, Vector3.One), new Following(new SplineFollower(Rail, 2f), Faces: false));

        Play(stage, 1f);

        Assert.Equal(2f, stage.World.Get<Transform>(cart).Position.X, 1e-3f);
        Assert.Equal(tilted, stage.World.Get<Transform>(cart).Rotation);
    }

    [Fact]
    public void ByHand_stops_it()
    {
        using var stage = Stage();
        var cart = stage.World.Spawn(Transform.At(Vector3.Zero), new Following(new SplineFollower(Rail, 2f)), new ByHand());

        Play(stage, 1f);

        Assert.Equal(0f, stage.World.Get<Transform>(cart).Position.X);
        Assert.Equal(0f, stage.World.Get<Following>(cart).Follower.Distance);
    }

    [Fact]
    public void It_holds_at_scale_zero()
    {
        using var stage = Stage();
        var cart = stage.World.Spawn(Transform.At(Vector3.Zero), new Following(new SplineFollower(Rail, 2f)));
        stage.Run.Ticks(1);
        float before = stage.World.Get<Transform>(cart).Position.X;
        stage.Run.Time.Scale = 0f;

        Play(stage, 1f);

        Assert.Equal(before, stage.World.Get<Transform>(cart).Position.X);
    }

    [Fact]
    public void A_scene_file_can_hold_one_that_turns_round_at_the_ends()
    {
        using var stage = Stage("""
            "cart": {
              "tag": "cart",
              "transform": {},
              "following": { "spline": { "points": [[0, 0, 0], [5, 0, 0], [10, 0, 0]] }, "speed": 4, "loop": "pingPong", "distance": 1 }
            }
            """);
        stage.Open("room");

        Play(stage, 1f);
        Assert.Equal(5f, stage.World.Get<Transform>(stage["cart"]).Position.X, 1e-2f);

        // Nine metres to the end from its start, then three back.
        Play(stage, 2f);
        Assert.Equal(7f, stage.World.Get<Transform>(stage["cart"]).Position.X, 1e-2f);
    }

    [Fact]
    public void A_file_path_through_one_point_says_so()
    {
        using var stage = Stage("""
            "cart": { "transform": {}, "following": { "spline": { "points": [[0, 0, 0]] }, "speed": 4 } }
            """);

        var error = Assert.Throws<ContentException>(() => stage.Open("room"));

        Assert.Contains("A spline needs at least two points.", error.Message);
    }
}
