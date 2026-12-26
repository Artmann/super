using Microsoft.Extensions.DependencyInjection;
using System.Numerics;
using Super.Testing;

namespace Super.Tests;

public class OnRigTests
{
    private const float Tolerance = 0.0001f;

    private readonly World _world = new();
    private readonly View _view = new();

    // No lag, so the camera is always eight behind and five above where it was last told to look.
    private readonly FollowCamera _follow = new() { Offset = new Vector3(0f, 5f, 8f), Lag = 0f };

    private static Vector3 At(float x) => new(x, 0f, 0f);

    private Camera Shot(float blend = 0f)
    {
        _view.Begin(blend);
        WorldFrame.Describe(_view, _world);
        return _view.Shot;
    }

    private sealed class Follower(Scenes scenes) : IGame
    {
        public FollowCamera Follow { get; } = new() { Offset = new Vector3(0f, 5f, 8f), Lag = 0f };

        public void Load() => scenes.Go(scene =>
        {
            Follow.Update(new Vector3(7f, 0f, 0f), 0f);
            scene.Spawn(new OnRig(Follow));
        });

        public void Update(GameTime time)
        {
            if (time.Tick >= 1)
            {
                Follow.Update(new Vector3(7f + time.Tick, 0f, 0f), time.TickSeconds);
            }
        }
    }

    [Fact]
    public void An_entity_on_a_rig_shows_the_rigs_camera()
    {
        _follow.Update(At(3f), 0.5f);
        _world.Spawn(new OnRig(_follow));

        WorldRigs.Show(_world);

        var shot = Shot();
        Assert.Equal(new Vector3(3f, 5f, 8f), shot.Position);
        Assert.Equal(At(3f), shot.Target);
    }

    [Fact]
    public void A_rig_that_moves_is_blended_between_ticks()
    {
        _follow.Update(At(0f), 0.5f);
        _world.Spawn(new OnRig(_follow));
        WorldRigs.Show(_world);

        LastTicks.Remember(_world);
        _follow.Update(At(4f), 0.5f);
        WorldRigs.Show(_world);

        Assert.Equal(1f, Shot(0.25f).Position.X, Tolerance);
    }

    [Fact]
    public void A_rig_that_jumped_cuts()
    {
        _follow.Update(At(0f), 0.5f);
        _world.Spawn(new OnRig(_follow));
        WorldRigs.Show(_world);

        LastTicks.Remember(_world);
        _follow.Jump();
        _follow.Update(At(4f), 0.5f);
        WorldRigs.Show(_world);

        Assert.Equal(4f, Shot(0.25f).Position.X, Tolerance);
    }

    [Fact]
    public void A_rig_first_updated_after_its_entity_was_spawned_cuts_to_its_place()
    {
        _world.Spawn(new OnRig(_follow));
        WorldRigs.Show(_world);
        Assert.Equal(new Vector3(0f, 5f, 8f), Shot().Position);

        LastTicks.Remember(_world);
        _follow.Update(At(4f), 0.5f);
        WorldRigs.Show(_world);

        Assert.Equal(4f, Shot(0.25f).Position.X, Tolerance);
    }

    [Fact]
    public void The_game_loop_shows_a_rig_built_with_a_scene_and_follows_it()
    {
        using var run = HeadlessGame.Create<Follower>(seed: 1);

        // The scene is built at the end of the first tick, and the camera is on its rig straight away.
        run.Ticks(1);
        Assert.Equal(new Vector3(7f, 5f, 8f), run.World.ActiveCamera()!.Value.Position);

        // Tick 1 moves the rig to 8.
        run.Ticks(1);
        Assert.Equal(new Vector3(8f, 5f, 8f), run.World.ActiveCamera()!.Value.Position);
    }

    /// <summary>A game that does only what a test tells it to each tick.</summary>
    private sealed class Scripted : IGame
    {
        public Action<GameTime>? Each { get; set; }

        public void Load()
        {
        }

        public void Update(GameTime time) => Each?.Invoke(time);
    }

    /// <summary>Something in the way of every arm, this far along it.</summary>
    private sealed class WallAt(float metres) : ICameraObstacles
    {
        public float? Distance(Ray arm, float length) => metres < length ? metres : null;
    }

    private static Vector3 CameraOf(HeadlessRun<Scripted> run) => run.World.ActiveCamera()!.Value.Position;

    [Fact]
    public void A_follow_camera_tracks_its_target_with_no_call()
    {
        using var run = HeadlessGame.Create<Scripted>(seed: 1);
        var target = run.World.Spawn(Transform.At(At(3f)));
        run.World.Spawn(new OnRig(_follow) { Target = target });

        run.Ticks(1);
        Assert.Equal(new Vector3(3f, 5f, 8f), CameraOf(run));

        run.World.Get<Transform>(target).Position = At(9f);
        run.Ticks(1);
        Assert.Equal(new Vector3(9f, 5f, 8f), CameraOf(run));
    }

    [Fact]
    public void It_follows_where_the_target_is_in_the_world_not_beside_its_parent()
    {
        using var run = HeadlessGame.Create<Scripted>(seed: 1);
        var cart = run.World.Spawn(Transform.At(At(10f)));
        var rider = run.World.Spawn(Transform.At(At(1f)), new Parent(cart));
        run.World.Spawn(new OnRig(_follow) { Target = rider });

        run.Ticks(1);

        Assert.Equal(new Vector3(11f, 5f, 8f), CameraOf(run));
    }

    [Fact]
    public void A_rig_stepped_by_hand_is_not_stepped_again()
    {
        using var run = HeadlessGame.Create<Scripted>(seed: 1);
        var target = run.World.Spawn(Transform.At(At(3f)));
        run.World.Spawn(new OnRig(_follow) { Target = target });
        run.Game.Each = _ => _follow.Update(At(20f), 0f);

        run.Ticks(2);
        Assert.Equal(new Vector3(20f, 5f, 8f), CameraOf(run));

        // Once the game stops, the target has it again.
        run.Game.Each = null;
        run.Ticks(1);
        Assert.Equal(new Vector3(3f, 5f, 8f), CameraOf(run));
    }

    [Fact]
    public void ByHand_leaves_the_rig_to_the_game()
    {
        using var run = HeadlessGame.Create<Scripted>(seed: 1);
        var target = run.World.Spawn(Transform.At(At(3f)));
        _follow.Update(At(20f), 0f);
        run.World.Spawn(new OnRig(_follow) { Target = target }, new ByHand());

        run.Ticks(2);

        Assert.Equal(new Vector3(20f, 5f, 8f), CameraOf(run));
    }

    [Fact]
    public void A_rig_whose_target_died_stays_put_and_does_not_throw()
    {
        using var run = HeadlessGame.Create<Scripted>(seed: 1);
        var target = run.World.Spawn(Transform.At(At(3f)));
        run.World.Spawn(new OnRig(_follow) { Target = target });
        run.Ticks(1);

        run.World.Destroy(target);
        run.Ticks(2);

        Assert.Equal(new Vector3(3f, 5f, 8f), CameraOf(run));
    }

    [Fact]
    public void At_scale_zero_a_rig_holds_and_one_that_KeepsRealTime_moves()
    {
        using var run = HeadlessGame.Create<Scripted>(seed: 1);
        var target = run.World.Spawn(Transform.At(At(0f)));
        var slow = new FollowCamera { Offset = new Vector3(0f, 5f, 8f), Lag = 0.2f };
        var steady = new FollowCamera { Offset = new Vector3(0f, 5f, 8f), Lag = 0.2f, KeepsRealTime = true };
        run.World.Spawn(new OnRig(slow) { Target = target });
        run.World.Spawn(new OnRig(steady) { Target = target });
        run.Ticks(1);

        run.Time.Scale = 0f;
        run.World.Get<Transform>(target).Position = At(10f);
        run.Ticks(60);

        // Two seconds is ten times the lag, so the one on real time has all but arrived.
        Assert.Equal(0f, slow.Current.Position.X);
        Assert.Equal(10f, steady.Current.Position.X, 0.01f);
    }

    [Fact]
    public void The_camera_does_not_trail_a_Tweened_target_by_a_tick()
    {
        using var run = HeadlessGame.Create<Scripted>(seed: 1);
        var target = run.World.Spawn(Transform.At(At(0f)), new Tweened { Position = Tween.Between(At(0f), At(100f), 10f).Loop() });
        run.World.Spawn(new OnRig(_follow) { Target = target });

        run.Ticks(7);

        float moved = run.World.Get<Transform>(target).Position.X;
        Assert.True(moved > 1f, $"The target only moved {moved}.");
        Assert.Equal(moved, run.World.ActiveCamera()!.Value.Target.X);
    }

    [Fact]
    public void A_boom_pulls_in_at_what_the_games_obstacles_say_is_in_the_way()
    {
        using var run = HeadlessGame.Create<Scripted>(seed: 1, services => services.AddSingleton<ICameraObstacles>(new WallAt(2f)));
        var boom = new BoomCamera { Length = 6f, Pitch = 0f, Pivot = Vector3.Zero, Margin = 0.2f };
        var target = run.World.Spawn(Transform.At(At(3f)));
        run.World.Spawn(new OnRig(boom) { Target = target });

        run.Ticks(1);

        // Straight behind the target, a margin short of the wall two metres back.
        Assert.Equal(new Vector3(3f, 0f, 1.8f), CameraOf(run));
    }

    [Fact]
    public void A_boom_keeps_its_whole_arm_when_the_game_has_no_obstacles()
    {
        using var run = HeadlessGame.Create<Scripted>(seed: 1);
        var boom = new BoomCamera { Length = 6f, Pitch = 0f, Pivot = Vector3.Zero };
        var target = run.World.Spawn(Transform.At(At(3f)));
        run.World.Spawn(new OnRig(boom) { Target = target });

        run.Ticks(1);

        Assert.Equal(new Vector3(3f, 0f, 6f), CameraOf(run));
    }
}
