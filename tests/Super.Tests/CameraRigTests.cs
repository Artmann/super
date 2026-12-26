using System.Numerics;

namespace Super.Tests;

public class CameraRigTests
{
    private const float Tick = 1f / 30f;

    private static void AssertNear(Vector3 expected, Vector3 actual, float within = 0.001f)
    {
        Assert.True(Vector3.Distance(expected, actual) < within, $"Expected {expected}, got {actual}");
    }

    [Fact]
    public void A_boom_sits_behind_the_pivot_at_its_length()
    {
        var boom = new BoomCamera { Yaw = 0f, Pitch = 0f, Length = 6f, Pivot = new Vector3(0f, 1.5f, 0f) };
        boom.Update(new Vector3(2f, 0f, 0f), Tick);
        AssertNear(new Vector3(2f, 1.5f, 6f), boom.Current.Position);
        AssertNear(new Vector3(2f, 1.5f, 0f), boom.Current.Target);
    }

    [Fact]
    public void A_shoulder_slides_the_view_sideways()
    {
        var boom = new BoomCamera { Pitch = 0f, Pivot = Vector3.Zero, Length = 6f, Shoulder = 1f };
        boom.Update(Vector3.Zero, Tick);
        AssertNear(new Vector3(1f, 0f, 6f), boom.Current.Position);
        AssertNear(new Vector3(1f, 0f, 0f), boom.Current.Target);
    }

    [Fact]
    public void The_arm_runs_from_the_pivot_to_the_camera()
    {
        var boom = new BoomCamera { Yaw = 1f, Pitch = 0.4f, Length = 6f };
        boom.Update(Vector3.One, Tick);
        var arm = boom.Arm(Vector3.One);
        AssertNear(boom.Current.Target, arm.Origin);
        AssertNear(boom.Current.Position, arm.Origin + arm.Direction * 6f);
    }

    [Fact]
    public void A_wall_pulls_the_boom_in_at_once_and_leaves_a_margin()
    {
        var boom = new BoomCamera { Pitch = 0f, Pivot = Vector3.Zero, Length = 6f, Margin = 0.5f };
        boom.Update(Vector3.Zero, Tick);
        boom.Update(Vector3.Zero, Tick, blockedAt: 2f);
        Assert.Equal(1.5f, boom.Current.Position.Z, 3);
    }

    [Fact]
    public void A_boom_eases_back_out_once_the_wall_is_gone()
    {
        var boom = new BoomCamera { Pitch = 0f, Pivot = Vector3.Zero, Length = 6f, Margin = 0f, ReturnLag = 0.3f };
        boom.Update(Vector3.Zero, Tick);
        boom.Update(Vector3.Zero, Tick, blockedAt: 2f);
        boom.Update(Vector3.Zero, Tick);
        Assert.InRange(boom.Current.Position.Z, 2.01f, 3f);

        for (int i = 0; i < 300; i++)
        {
            boom.Update(Vector3.Zero, Tick);
        }

        Assert.Equal(6f, boom.Current.Position.Z, 2);
    }

    [Fact]
    public void A_wall_right_up_against_the_pivot_never_turns_the_boom_inside_out()
    {
        var boom = new BoomCamera { Pitch = 0f, Pivot = Vector3.Zero, Length = 6f, Margin = 0.5f, MinLength = 0.25f };
        boom.Update(Vector3.Zero, Tick, blockedAt: 0f);
        Assert.Equal(0.25f, boom.Current.Position.Z, 3);
    }

    [Fact]
    public void A_wall_past_the_end_of_the_boom_changes_nothing()
    {
        var boom = new BoomCamera { Pitch = 0f, Pivot = Vector3.Zero, Length = 6f };
        boom.Update(Vector3.Zero, Tick, blockedAt: 50f);
        Assert.Equal(6f, boom.Current.Position.Z, 3);
    }

    [Fact]
    public void Zooming_a_boom_keeps_inside_its_limits()
    {
        var boom = new BoomCamera { Length = 6f, MinLength = 2f, MaxLength = 8f };
        boom.Zoom(100f);
        Assert.Equal(2f, boom.Length);
        boom.Zoom(-100f);
        Assert.Equal(8f, boom.Length);
    }

    [Fact]
    public void A_stick_walks_where_a_third_person_camera_faces()
    {
        var boom = new BoomCamera { Yaw = MathF.PI / 2f };
        AssertNear(-Vector3.UnitX, boom.Walk(Vector2.UnitY));
        AssertNear(-Vector3.UnitZ, boom.Walk(Vector2.UnitX));
    }

    [Fact]
    public void A_jump_skips_the_blend()
    {
        var boom = new BoomCamera();
        boom.Update(Vector3.Zero, Tick);
        boom.Jump();
        boom.Update(new Vector3(100f, 0f, 0f), Tick);
        Assert.Equal(boom.Current, boom.At(0f));
    }

    [Fact]
    public void First_person_sits_at_eye_height_above_the_feet()
    {
        var eyes = new FirstPersonCamera { EyeHeight = 1.7f };
        eyes.Update(new Vector3(1f, 0f, 2f));
        AssertNear(new Vector3(1f, 1.7f, 2f), eyes.Current.Position);
    }

    [Fact]
    public void First_person_starts_looking_along_minus_z()
    {
        var eyes = new FirstPersonCamera();
        eyes.Update(Vector3.Zero);
        var look = Vector3.Normalize(eyes.Current.Target - eyes.Current.Position);
        AssertNear(-Vector3.UnitZ, look);
    }

    [Fact]
    public void Moving_the_mouse_right_and_down_looks_right_and_down()
    {
        var eyes = new FirstPersonCamera();
        eyes.Turn(new Vector2(0.2f, 0.3f));
        eyes.Update(Vector3.Zero);
        var look = eyes.Current.Target - eyes.Current.Position;
        Assert.True(look.X > 0f);
        Assert.True(look.Y < 0f);
    }

    [Fact]
    public void First_person_stops_short_of_looking_straight_up()
    {
        var eyes = new FirstPersonCamera();
        eyes.Turn(new Vector2(0f, -100f));
        Assert.Equal(1.5f, eyes.Pitch);
    }

    [Fact]
    public void Walking_stays_level_however_far_up_you_look()
    {
        var eyes = new FirstPersonCamera { Yaw = MathF.PI / 2f, Pitch = 1f };
        AssertNear(-Vector3.UnitX, eyes.Walk(Vector2.UnitY));
        AssertNear(-Vector3.UnitZ, eyes.Walk(Vector2.UnitX));
    }

    [Fact]
    public void Top_down_looks_straight_down_at_its_center()
    {
        var top = new TopDownCamera { Size = 30f, Lag = 0f };
        top.Update(new Vector3(4f, 0f, 5f), Tick);
        var ground = top.Current.Ray(new Vector2(640f, 360f), new Vector2(1280f, 720f)).Ground();
        Assert.True(top.Current.IsOrthographic);
        Assert.Equal(30f, top.Current.Size);
        AssertNear(new Vector3(4f, 0f, 5f), ground!.Value);
        AssertNear(-Vector3.UnitY, Vector3.Normalize(top.Current.Target - top.Current.Position));
    }

    [Fact]
    public void Panning_moves_the_top_down_view_the_way_the_screen_faces()
    {
        var top = new TopDownCamera { Lag = 0f };
        top.Update(Vector3.Zero, Tick);
        top.Pan(new Vector2(3f, 2f));
        top.Update(Tick);
        AssertNear(new Vector3(3f, 0f, -2f), top.Center);
        AssertNear(new Vector3(3f, 0f, -2f), top.Current.Target);
    }

    [Fact]
    public void Zooming_in_shows_less_and_keeps_inside_its_limits()
    {
        var top = new TopDownCamera { Size = 20f, MinSize = 5f, MaxSize = 40f };
        top.Zoom(1f);
        Assert.True(top.Size < 20f);
        top.Zoom(100f);
        Assert.Equal(5f, top.Size);
        top.Zoom(-100f);
        Assert.Equal(40f, top.Size);
    }

    [Fact]
    public void An_overhead_camera_eases_towards_its_center()
    {
        var top = new TopDownCamera { Lag = 0.2f };
        top.Update(Vector3.Zero, Tick);
        top.Update(new Vector3(10f, 0f, 0f), Tick);
        Assert.InRange(top.Current.Target.X, 0.1f, 5f);
    }

    [Fact]
    public void Panning_shows_on_the_next_tick_while_zooming_still_eases()
    {
        var top = new TopDownCamera { Size = 20f, Lag = 0.5f };
        top.Update(Vector3.Zero, Tick);
        top.Pan(new Vector2(3f, 2f));
        top.Zoom(1f);
        top.Update(Tick);
        AssertNear(new Vector3(3f, 0f, -2f), top.Current.Target);
        Assert.InRange(top.Current.Size, top.Size + 0.01f, 19.99f);
    }

    [Fact]
    public void Panning_while_following_keeps_the_rest_of_the_ease()
    {
        // Followed from 0 to 10 along x, the view is partway. A pan up the screen moves
        // it by exactly the pan, and the ease towards x = 10 carries on from there.
        var eased = new TopDownCamera { Lag = 0.5f };
        eased.Update(Vector3.Zero, Tick);
        eased.Update(new Vector3(10f, 0f, 0f), Tick);
        var before = eased.Current.Target;
        eased.Pan(new Vector2(0f, 4f));
        eased.Update(Tick);

        var unpanned = new TopDownCamera { Lag = 0.5f };
        unpanned.Update(Vector3.Zero, Tick);
        unpanned.Update(new Vector3(10f, 0f, 0f), Tick);
        unpanned.Update(Tick);

        Assert.InRange(before.X, 0.1f, 5f);
        AssertNear(unpanned.Current.Target + new Vector3(0f, 0f, -4f), eased.Current.Target);
    }

    [Fact]
    public void A_jumped_overhead_camera_is_at_its_new_center_size_and_turn_after_one_update()
    {
        var iso = new IsometricCamera { Size = 20f, Lag = 0.5f };
        iso.Update(Vector3.Zero, Tick);
        iso.Center = new Vector3(40f, 0f, -12f);
        iso.Size = 8f;
        iso.Turn(1);
        iso.Jump();
        iso.Update(Tick);

        var settled = new IsometricCamera { Center = new Vector3(40f, 0f, -12f), Size = 8f, Lag = 0f };
        settled.Turn(1);
        settled.Update(Tick);
        AssertNear(settled.Current.Target, iso.Current.Target);
        AssertNear(settled.Current.Position, iso.Current.Position, 0.01f);
        Assert.Equal(8f, iso.Current.Size);
        Assert.Equal(iso.Current, iso.Previous);
    }

    [Fact]
    public void Isometric_uses_the_true_angle()
    {
        var iso = new IsometricCamera { Lag = 0f };
        iso.Update(Vector3.Zero, Tick);
        var look = Vector3.Normalize(iso.Current.Target - iso.Current.Position);
        Assert.True(iso.Current.IsOrthographic);
        Assert.Equal(-MathF.Atan(1f / MathF.Sqrt(2f)), MathF.Asin(look.Y), 3);
        Assert.Equal(MathF.Abs(look.X), MathF.Abs(look.Z), 3);
    }

    [Fact]
    public void Isometric_turns_in_quarters_and_eases_there()
    {
        var iso = new IsometricCamera { Lag = 0.2f };
        iso.Update(Vector3.Zero, Tick);
        var before = iso.Current.Position;
        iso.Turn(1);
        iso.Update(Tick);
        Assert.NotEqual(before, iso.Current.Position);

        for (int i = 0; i < 300; i++)
        {
            iso.Update(Tick);
        }

        AssertNear(new Vector3(before.Z, before.Y, -before.X), iso.Current.Position, 0.01f);
    }

    [Fact]
    public void Panning_an_isometric_view_follows_its_turn()
    {
        var iso = new IsometricCamera { Yaw = 0f, Lag = 0f };
        iso.Pan(Vector2.UnitY);
        AssertNear(-Vector3.UnitZ, iso.Center);

        // Turned a quarter, up the screen runs along -X instead.
        var turned = new IsometricCamera { Yaw = MathF.PI / 2f, Lag = 0f };
        turned.Pan(Vector2.UnitY);
        AssertNear(-Vector3.UnitX, turned.Center);
    }

    [Fact]
    public void Clicking_on_an_isometric_view_finds_the_ground_under_the_pixel()
    {
        var iso = new IsometricCamera { Size = 20f, Lag = 0f };
        iso.Update(new Vector3(3f, 0f, -2f), Tick);
        var screen = new Vector2(1280f, 720f);
        var middle = iso.Current.Ray(screen / 2f, screen).Ground();
        var above = iso.Current.Ray(new Vector2(640f, 0f), screen).Ground();
        AssertNear(new Vector3(3f, 0f, -2f), middle!.Value);
        Assert.True(Vector3.Distance(middle.Value, above!.Value) > 10f, "A tilted view sees further up the screen");
    }

    [Fact]
    public void The_rigs_blend_between_ticks()
    {
        var top = new TopDownCamera { Lag = 0f };
        top.Update(Vector3.Zero, Tick);
        top.Update(new Vector3(10f, 0f, 0f), Tick);
        Assert.Equal(5f, top.At(0.5f).Target.X, 3);
    }

    [Fact]
    public void Rigs_allocate_nothing()
    {
        var boom = new BoomCamera();
        var eyes = new FirstPersonCamera();
        var iso = new IsometricCamera();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            boom.Turn(Vector2.One * 0.01f);
            boom.Update(Vector3.One, Tick, blockedAt: 2f);
            eyes.Update(Vector3.One);
            iso.Update(Vector3.One, Tick);
            _ = boom.At(0.5f);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private sealed class LowCamera() : OverheadCamera(0f, 1f)
    {
        protected override Camera Build(Vector3 center, float size, float yaw) =>
            new(center + new Vector3(0f, size, 0f), center);
    }

    [Fact]
    public void A_derived_overhead_camera_builds_its_own_camera_and_still_blends()
    {
        var low = new LowCamera { Lag = 0f, Size = 10f };
        low.Update(Vector3.Zero, Tick);
        Assert.False(low.Current.IsOrthographic);
        AssertNear(new Vector3(0f, 10f, 0f), low.Current.Position);

        low.Update(new Vector3(4f, 0f, 0f), Tick);
        AssertNear(Vector3.Zero, low.Previous.Target);
        AssertNear(new Vector3(2f, 0f, 0f), low.At(0.5f).Target);
    }

    // A rig a game writes itself, from the same maths the built-in rigs use.
    private sealed class PoleCamera : CameraRig
    {
        public void Update(Vector3 target, float yaw, float length) =>
            ShowNext(new Camera(target + CameraTurn.Behind(yaw, 0f) * length, target));
    }

    [Fact]
    public void A_rig_of_my_own_shows_what_it_builds()
    {
        var pole = new PoleCamera();

        pole.Update(new Vector3(1f, 0f, 0f), yaw: 0f, length: 3f);

        AssertNear(new Vector3(1f, 0f, 3f), pole.Current.Position);
    }

    [Fact]
    public void The_rigs_maths_is_public_so_a_game_can_write_a_rig()
    {
        Assert.True(typeof(CameraTurn).IsPublic);
    }

    [Fact]
    public void An_orbit_shot_and_an_orbit_camera_agree()
    {
        var target = new Vector3(2f, 0f, -1f);
        var orbit = new OrbitCamera { Yaw = 0.7f, Pitch = 0f, Distance = 5f };
        orbit.Update(target);

        var shot = Shot.Orbit(1f, () => target, new OrbitPath(Radius: 5f, Height: 0f, FromAngle: 0.7f, ToAngle: 0.7f));

        AssertNear(orbit.Current.Position, shot.CameraAt(0.5f).Position, within: 1e-5f);
    }

    [Fact]
    public void An_orbit_shot_is_where_it_was_before_it_shared_the_rigs_maths()
    {
        var shot = Shot.Orbit(1f, () => Vector3.Zero, new OrbitPath(Radius: 4f, Height: 2f, FromAngle: 0f, ToAngle: MathF.PI), easing: Easing.Linear);

        // Half way from 0 to pi is a quarter turn: out along +x, two up.
        AssertNear(new Vector3(4f, 2f, 0f), shot.CameraAt(0.5f).Position, within: 1e-5f);
    }

    [Fact]
    public void A_fly_camera_moving_ahead_at_yaw_zero_goes_down_minus_z()
    {
        var fly = new FlyCamera { Position = new Vector3(1f, 2f, 3f) };

        fly.Move(new Vector3(0f, 0f, 2f), seconds: 1f);
        fly.Update();

        AssertNear(new Vector3(1f, 2f, 1f), fly.Current.Position);
    }

    [Fact]
    public void A_fly_camera_moves_right_and_up_by_where_it_faces()
    {
        // Turned a quarter left, it faces -x, so its right is -z.
        var fly = new FlyCamera { Yaw = MathF.PI / 2f };

        fly.Move(new Vector3(4f, 6f, 0f), seconds: 0.5f);
        fly.Update();

        AssertNear(new Vector3(0f, 3f, -2f), fly.Current.Position);
    }

    [Fact]
    public void A_fly_camera_keeps_level_when_it_looks_down()
    {
        var fly = new FlyCamera { Pitch = -1f };

        fly.Move(new Vector3(0f, 0f, 1f), seconds: 1f);

        AssertNear(new Vector3(0f, 0f, -1f), fly.Position);
    }

    [Fact]
    public void A_fly_camera_looks_where_it_is_turned_from_where_it_is()
    {
        var fly = new FlyCamera { Position = new Vector3(0f, 5f, 0f), LooksAhead = 2f };
        fly.Turn(new Vector2(0f, -MathF.PI / 6f));

        fly.Update();

        // Looking up 30 degrees, two ahead: cos 30 * 2 along -z and sin 30 * 2 up.
        AssertNear(new Vector3(0f, 6f, -1.7320508f), fly.Current.Target);
    }

    [Fact]
    public void A_fly_cameras_pitch_stops_at_the_limit()
    {
        var fly = new FlyCamera();

        fly.Turn(new Vector2(0f, -10f));

        Assert.Equal(CameraTurn.PitchLimit, fly.Pitch);
    }

    [Fact]
    public void A_fly_camera_can_be_placed_before_it_is_shown()
    {
        // A game keeps it above the ground by setting Position between Move and Update.
        var fly = new FlyCamera();
        fly.Move(new Vector3(0f, -9f, 0f), seconds: 1f);
        fly.Position = fly.Position with { Y = 2f };

        fly.Update();

        Assert.Equal(2f, fly.Current.Position.Y);
    }
}
