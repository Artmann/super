using System.Numerics;
using Super.Testing;

namespace Super.Tests.SceneFiles;

public class TweenedTests
{
    private static readonly Vector3 Far = new(10f, 0f, 0f);

    private static SceneStage Stage(string entities = "") =>
        new(new MemoryContent { ["scenes/room.scene"] = $"{{ \"entities\": {{ {entities} }} }}" });

    /// <summary>Plays this many seconds of ticks.</summary>
    private static void Play(SceneStage stage, float seconds) => stage.Run.Ticks((long)MathF.Round(seconds * stage.Run.Time.TicksPerSecond));

    private static float X(SceneStage stage, Entity entity) => stage.World.Get<Transform>(entity).Position.X;

    [Fact]
    public void A_tweened_entity_is_halfway_after_half_its_seconds_with_no_call_from_the_game()
    {
        using var stage = Stage();
        var lift = stage.World.Spawn(Transform.At(Vector3.Zero), new Tweened { Position = Tween.Between(Vector3.Zero, Far, 2f) });

        Play(stage, 1f);

        Assert.Equal(5f, X(stage, lift), 1e-3f);
    }

    [Fact]
    public void It_turns_and_grows_the_entity_too_and_leaves_alone_what_it_has_no_tween_for()
    {
        using var stage = Stage();
        var quarter = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f);
        var door = stage.World.Spawn(
            Transform.At(new Vector3(3f, 4f, 5f)),
            new Tweened { Rotation = Tween.Between(Quaternion.Identity, quarter, 1f), Scale = Tween.Between(Vector3.One, new Vector3(2f), 1f) });

        Play(stage, 1f);

        var transform = stage.World.Get<Transform>(door);
        Assert.Equal(new Vector3(3f, 4f, 5f), transform.Position);
        Assert.Equal(quarter.Y, transform.Rotation.Y, 1e-4f);
        Assert.Equal(2f, transform.Scale.X, 1e-4f);
    }

    [Fact]
    public void A_finished_tween_takes_its_component_off_and_leaves_the_entity_at_the_end()
    {
        using var stage = Stage();
        var lift = stage.World.Spawn(Transform.At(Vector3.Zero), new Tweened { Position = Tween.Between(Vector3.Zero, Far, 0.5f) });

        Play(stage, 0.4f);
        Assert.True(stage.World.Has<Tweened>(lift));

        Play(stage, 0.2f);

        Assert.False(stage.World.Has<Tweened>(lift));
        Assert.Equal(Far, stage.World.Get<Transform>(lift).Position);
    }

    [Fact]
    public void An_endless_tween_stays_on()
    {
        using var stage = Stage();
        var lift = stage.World.Spawn(Transform.At(Vector3.Zero), new Tweened { Position = Tween.Between(Vector3.Zero, Far, 0.5f).Yoyo() });

        Play(stage, 2.2f);

        Assert.True(stage.World.Has<Tweened>(lift));
        // Four trips of half a second and 0.2 s of the fifth, which goes out again: four tenths of the way.
        Assert.Equal(4f, X(stage, lift), 0.05f);
    }

    [Fact]
    public void DestroyWhenDone_destroys_the_entity_on_the_tick_it_completes()
    {
        using var stage = Stage();
        var puff = stage.World.Spawn(
            Transform.At(Vector3.Zero),
            new Tweened { Scale = Tween.Between(Vector3.One, Vector3.Zero, 0.5f), DestroyWhenDone = true });

        Play(stage, 0.4f);
        Assert.True(stage.World.IsAlive(puff));

        Play(stage, 0.2f);

        Assert.False(stage.World.IsAlive(puff));
    }

    [Fact]
    public void Nothing_moves_while_the_world_is_frozen()
    {
        using var stage = Stage();
        var lift = stage.World.Spawn(Transform.At(Vector3.Zero), new Tweened { Position = Tween.Between(Vector3.Zero, Far, 2f) });
        stage.Run.Time.Scale = 0f;

        Play(stage, 1f);

        Assert.Equal(0f, X(stage, lift));
    }

    [Fact]
    public void ByHand_leaves_it_to_the_game()
    {
        using var stage = Stage();
        var lift = stage.World.Spawn(Transform.At(Vector3.Zero), new Tweened { Position = Tween.Between(Vector3.Zero, Far, 2f) }, new ByHand());

        Play(stage, 1f);

        Assert.Equal(0f, X(stage, lift));
        Assert.True(stage.World.Has<Tweened>(lift));
    }

    [Fact]
    public void A_scene_file_can_hold_one_with_its_turn_in_degrees()
    {
        using var stage = Stage("""
            "lift": {
              "tag": "lift",
              "transform": {},
              "tweened": {
                "position": { "from": [0, 0, 0], "to": [10, 0, 0], "seconds": 2 },
                "rotation": { "from": [0, 0, 0], "to": [0, 90, 0], "seconds": 1, "easing": "linear" }
              }
            }
            """);
        stage.Open("room");

        // The tick that built the scene didn't move it, since it was built at that tick's end.
        Play(stage, 1f);

        var transform = stage.World.Get<Transform>(stage["lift"]);
        Assert.Equal(5f, transform.Position.X, 1e-3f);
        Assert.Equal(Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2f).Y, transform.Rotation.Y, 1e-4f);
    }

    [Fact]
    public void A_file_tween_can_ease_wait_and_go_there_and_back()
    {
        using var stage = Stage("""
            "lift": {
              "tag": "lift",
              "transform": {},
              "tweened": { "position": { "from": [0, 0, 0], "to": [10, 0, 0], "seconds": 1, "delay": 1, "easing": "in", "repeat": "yoyo" } }
            }
            """);
        stage.Open("room");

        Play(stage, 1.5f);

        // Half a second after its one-second wait, a cubic ease-in is an eighth of the way.
        Assert.Equal(1.25f, X(stage, stage["lift"]), 1e-2f);

        Play(stage, 1f);

        // Half way back: the same eighth from the other side of the trip.
        Assert.Equal(1.25f, X(stage, stage["lift"]), 1e-2f);
    }

    [Fact]
    public void Saving_the_scene_without_changing_a_tween_does_not_start_it_again()
    {
        const string lift = """
            "lift": { "tag": "lift", "transform": {}, "tweened": { "position": { "from": [0, 0, 0], "to": [10, 0, 0], "seconds": 2 } } }
            """;
        var files = new MemoryContent { ["scenes/room.scene"] = $"{{ \"entities\": {{ {lift} }} }}" };
        using var stage = new SceneStage(files);
        stage.Open("room");
        Play(stage, 1f);

        files["scenes/room.scene"] = $"{{ \"entities\": {{ {lift}, \"lamp\": {{ \"tag\": \"lamp\" }} }} }}";
        Assert.True(stage.Content.Data.Reload(new StringWriter()));
        stage.Run.Ticks(1);

        Assert.Single(stage.All("lamp"));
        Assert.InRange(X(stage, stage["lift"]), 5f, 5.5f);
    }

    [Fact]
    public void A_file_tween_with_no_time_says_so()
    {
        using var stage = Stage("""
            "lift": { "transform": {}, "tweened": { "position": { "from": [0, 0, 0], "to": [1, 0, 0], "seconds": 0 } } }
            """);

        var error = Assert.Throws<ContentException>(() => stage.Open("room"));

        Assert.Contains("seconds", error.Message);
    }
}
