using System.Numerics;
using Rendition;
using Rendition.Passes;
using Super.Testing;

namespace Super.Tests;

public class SplitScreenTests
{
    private const float Tolerance = 0.0001f;

    private static Camera At(float x) => new(new Vector3(x, 0f, 0f), new Vector3(x, 0f, -1f));

    /// <summary>
    /// Opens a split on tick 10, at 30 ticks a second, with whatever <see cref="Plan"/> says, and keeps the game's own
    /// camera at x 0.
    /// </summary>
    private sealed class Booth(SplitScreen split, Input input) : IGame
    {
        public static Action<SplitScreen> Plan { get; set; } = _ => { };

        public SplitScreen Split => split;

        /// <summary>The ray the mouse picks through the game's camera, as of the last tick.</summary>
        public Ray Picked { get; private set; }

        /// <summary>The view the last frame was drawn into.</summary>
        public View? Last { get; private set; }

        public void Update(GameTime time)
        {
            Picked = input.Mouse.Ray(At(0f));
            if (time.Tick == 10)
            {
                Plan(split);
            }
        }

        public void Draw(View view)
        {
            Last = view;
            view.Camera(At(0f));
        }
    }

    private static HeadlessRun<Booth> Start(Action<SplitScreen> plan)
    {
        Booth.Plan = plan;
        return HeadlessGame.Create<Booth>(1);
    }

    [Fact]
    public void A_closed_split_shows_one_camera()
    {
        using var run = Start(_ => { });

        run.Ticks(20);
        run.Frame(0.5f);

        Assert.False(run.Game.Split.IsOpen);
        Assert.Null(run.Split);
    }

    [Fact]
    public void Opening_with_no_time_splits_the_screen_in_half_at_once()
    {
        using var run = Start(split => split.Open(At(40f), seconds: 0f));

        run.Ticks(11);
        run.Frame(0f);

        Assert.True(run.Game.Split.IsOpen);
        Assert.Equal(1f, run.Game.Split.Progress);
        var (edge, camera) = run.Split!.Value;
        Assert.Equal(0.5f, edge, Tolerance);
        Assert.Equal(At(40f), camera);
        Assert.Equal(At(0f), run.Camera);
    }

    [Fact]
    public void A_slide_in_moves_the_line_from_the_right_edge_towards_the_middle()
    {
        using var run = Start(split => split.Open(At(40f), seconds: 1f, Easing.Linear));
        run.Ticks(10);
        run.Frame(0f);
        Assert.Null(run.Split);

        run.Ticks(4);
        run.Frame(0.5f);

        // 2.5 ticks is 1/12 of the second, so the line has gone 1/12 of the way from 1 to 0.5.
        Assert.Equal(1f - 0.5f / 12f, run.Split!.Value.Edge, Tolerance);
    }

    [Fact]
    public void A_split_moved_all_the_way_out_stays_open_and_can_move_back()
    {
        using var run = Start(split => split.Open(At(40f), seconds: 0f));
        run.Ticks(11);

        run.Game.Split.Move(0f, seconds: 0f);
        run.Ticks(1);
        run.Frame(0f);
        Assert.True(run.Game.Split.IsOpen);
        Assert.Null(run.Split);

        run.Game.Split.Move(1f, seconds: 0f);
        run.Ticks(1);
        run.Frame(0f);
        Assert.Equal(0.5f, run.Split!.Value.Edge, Tolerance);
    }

    [Fact]
    public void Progress_moves_through_a_slide()
    {
        using var run = Start(split => split.Open(At(40f), seconds: 1f, Easing.Linear));

        run.Ticks(14);

        // Three ticks into a one second slide at 30 ticks a second.
        Assert.Equal(0.1f, run.Game.Split.Progress, Tolerance);
    }

    [Fact]
    public void A_slide_that_interrupts_another_carries_on_from_where_it_had_got_to()
    {
        using var run = Start(split => split.Open(At(40f), seconds: 1f, Easing.Linear));
        run.Ticks(14);

        run.Game.Split.Close(1f, Easing.Linear);
        run.Ticks(1);

        Assert.Equal(0.1f * (1f - 1f / 30f), run.Game.Split.Progress, Tolerance);
    }

    [Fact]
    public void A_slide_in_ends_with_the_second_camera_at_its_full_share()
    {
        using var run = Start(split => split.Open(At(40f), seconds: 1f, Easing.Linear));

        run.Ticks(10 + 34);
        run.Frame(0.5f);

        Assert.Equal(1f, run.Game.Split.Progress);
        Assert.Equal(0.5f, run.Split!.Value.Edge, Tolerance);
    }

    [Fact]
    public void The_share_says_how_much_of_the_screen_the_second_camera_takes()
    {
        using var run = Start(split => split.Open(At(40f), new SplitOptions { Share = 0.3f }, seconds: 0f));

        run.Ticks(11);
        run.Frame(0f);

        Assert.Equal(0.7f, run.Split!.Value.Edge, Tolerance);
    }

    [Fact]
    public void Closing_slides_back_out_and_then_the_split_is_closed()
    {
        using var run = Start(split => split.Open(At(40f), seconds: 0f));
        run.Ticks(11);

        run.Game.Split.Close(1f, Easing.Linear);
        run.Ticks(3);
        run.Frame(0.5f);

        // 2.5 ticks into the slide out, a twelfth of the way back to the right edge.
        Assert.True(run.Game.Split.IsOpen);
        Assert.Equal(0.5f + 0.5f * 2.5f / 30f, run.Split!.Value.Edge, Tolerance);

        run.Ticks(32);
        run.Frame(0.5f);
        Assert.False(run.Game.Split.IsOpen);
        Assert.Equal(0f, run.Game.Split.Progress);
        Assert.Null(run.Split);
    }

    [Fact]
    public void Closing_with_no_time_closes_at_once()
    {
        using var run = Start(split => split.Open(At(40f), seconds: 0f));
        run.Ticks(11);

        run.Game.Split.Close(0f);
        run.Frame(0f);

        Assert.False(run.Game.Split.IsOpen);
        Assert.Null(run.Split);
    }

    [Fact]
    public void Moving_slides_an_open_split_to_another_progress()
    {
        using var run = Start(split => split.Open(At(40f), seconds: 0f));
        run.Ticks(11);

        run.Game.Split.Move(0.5f, 0f);
        run.Frame(0f);

        Assert.Equal(0.75f, run.Split!.Value.Edge, Tolerance);
    }

    [Fact]
    public void The_second_camera_can_follow_something()
    {
        using var run = Start(split => split.Open(At(40f), seconds: 0f));
        run.Ticks(11);

        run.Game.Split.Camera = At(55f);
        run.Frame(0f);

        Assert.Equal(At(55f), run.Split!.Value.Camera);
    }

    [Fact]
    public void A_split_too_narrow_to_see_isnt_drawn()
    {
        using var run = Start(split => split.Open(At(40f), seconds: 1f, Easing.Linear));

        run.Ticks(10);
        run.Frame(0f);
        Assert.Null(run.Split);

        // A tenth of a tick in is 0.0017 of the screen at half a share, and half a tick in is 0.0083.
        run.Ticks(2);
        run.Frame(0.1f);
        Assert.Null(run.Split);
        run.Frame(0.5f);
        Assert.NotNull(run.Split);
    }

    [Fact]
    public void Opening_again_slides_on_from_where_it_is()
    {
        using var run = Start(split => split.Open(At(40f), seconds: 0f));
        run.Ticks(11);
        run.Game.Split.Move(0.5f, 0f);

        run.Game.Split.Open(At(70f), seconds: 0f);
        run.Frame(0f);

        Assert.Equal(At(70f), run.Split!.Value.Camera);
        Assert.Equal(0.5f, run.Split!.Value.Edge, Tolerance);
    }

    private static void AssertDirection(Vector3 expected, Vector3 actual)
    {
        Assert.Equal(expected.X, actual.X, Tolerance);
        Assert.Equal(expected.Y, actual.Y, Tolerance);
        Assert.Equal(expected.Z, actual.Z, Tolerance);
    }

    [Fact]
    public void With_a_split_open_the_game_camera_is_shown_centred_in_the_left_part_and_the_screen_agrees()
    {
        using var run = Start(split => split.Open(At(40f), seconds: 0f));
        run.Ticks(11);
        run.Frame(0f);

        // The camera looks down -z from the origin, so (0, 0, -1) is its target. Half a share leaves the left half
        // 0.5 of the screen wide, with its middle a quarter in.
        var target = new Vector3(0f, 0f, -1f);
        var at = run.ShownCamera.Pixel(target, run.ScreenSize)!.Value;
        Assert.Equal(0.25f * run.ScreenSize.X, at.X, 0.01f);
        Assert.Equal(0.5f * run.ScreenSize.Y, at.Y, 0.01f);

        // A ray through that pixel runs along the camera's own line of sight.
        var ray = run.ShownCamera.Ray(at, run.ScreenSize);
        AssertDirection(-Vector3.UnitZ, ray.Direction);

        // The game's own camera is untouched, and the unshifted one would put the target in the middle of the screen.
        Assert.Equal(At(0f), run.Camera);
        Assert.Equal(0.5f * run.ScreenSize.X, At(0f).Pixel(target, run.ScreenSize)!.Value.X, 0.01f);
    }

    [Fact]
    public void The_frame_is_projected_through_the_shifted_camera()
    {
        using var run = Start(split => split.Open(At(40f), new SplitOptions { Share = 0.3f }, seconds: 0f));
        run.Ticks(11);
        run.Frame(0f);

        var (view, projection) = FramePicture.Matrices(run.Game.Last!, run.ScreenSize.X / run.ScreenSize.Y);

        // Edge 0.7: the target is 0.7 - 1 of a half screen left of the middle.
        var clip = Vector4.Transform(new Vector4(0f, 0f, -1f, 1f), view * projection);
        Assert.Equal(-0.3f, clip.X / clip.W, Tolerance);
        Assert.Equal(0f, clip.Y / clip.W, Tolerance);
    }

    [Fact]
    public void The_mouse_picks_through_what_the_left_part_shows()
    {
        using var run = Start(split => split.Open(At(40f), seconds: 0f));
        run.Ticks(11);

        // A quarter across the screen is the middle of the left half, which shows the game camera's target.
        run.Input.MoveMouse(new Vector2(0.25f * run.ScreenSize.X, 0.5f * run.ScreenSize.Y));
        run.Ticks(2);

        AssertDirection(-Vector3.UnitZ, run.Game.Picked.Direction);
    }

    [Fact]
    public void The_mouse_in_the_middle_of_the_screen_picks_right_of_the_target_while_the_split_is_open()
    {
        using var run = Start(split => split.Open(At(40f), seconds: 0f));
        run.Ticks(11);

        run.Input.MoveMouse(new Vector2(0.5f * run.ScreenSize.X, 0.5f * run.ScreenSize.Y));
        run.Ticks(2);

        Assert.True(run.Game.Picked.Direction.X > 0.1f, $"The middle of the screen is right of the left half's middle, but the ray is {run.Game.Picked.Direction}.");
    }

    [Fact]
    public void Closing_the_split_gives_the_camera_back_its_place()
    {
        using var run = Start(split => split.Open(At(40f), seconds: 0f));
        run.Ticks(11);
        run.Game.Split.Close(0f);
        run.Frame(0f);

        Assert.Equal(At(0f), run.ShownCamera);
        Assert.Equal(At(0f), run.Game.Split.Seen(At(0f)));
        run.Input.MoveMouse(new Vector2(0.5f * run.ScreenSize.X, 0.5f * run.ScreenSize.Y));
        run.Ticks(2);
        AssertDirection(-Vector3.UnitZ, run.Game.Picked.Direction);
    }

    [Fact]
    public void Opening_keeps_the_options_the_game_set()
    {
        using var run = Start(split =>
        {
            split.Options = new SplitOptions { Share = 0.3f, DividerWidth = 9f };
            split.Open(At(40f), seconds: 0f);
        });

        run.Ticks(11);
        run.Frame(0f);

        Assert.Equal(0.7f, run.Split!.Value.Edge, Tolerance);
        Assert.Equal(9f, run.Game.Split.Options.DividerWidth);
    }

    [Fact]
    public void Mistakes_in_the_options_and_times_throw()
    {
        using var run = Start(_ => { });
        var split = run.Game.Split;

        Assert.Throws<ArgumentOutOfRangeException>(() => split.Open(At(1f), new SplitOptions { Share = 0f }));
        Assert.Throws<ArgumentOutOfRangeException>(() => split.Open(At(1f), new SplitOptions { Share = 1.5f }));
        Assert.Throws<ArgumentOutOfRangeException>(() => split.Open(At(1f), new SplitOptions { DividerWidth = -1f }));
        Assert.Throws<ArgumentOutOfRangeException>(() => split.Open(At(1f), seconds: -1f));
        Assert.Throws<ArgumentOutOfRangeException>(() => split.Close(float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => split.Move(1.5f, 1f));
        Assert.Throws<ArgumentNullException>(() => split.Open(At(1f), null!));
        Assert.False(split.IsOpen);
    }

    [Fact]
    public void The_split_goes_to_the_renderer_as_a_line_and_a_colour_in_light()
    {
        var split = new SplitSettings { Edge = 0.6f, DividerWidth = 6f, DividerColor = new Vector3(-1f, 0.5f, 2f) };

        var constants = TransitionConstants.From(new ScreenTransition(), split);

        Assert.Equal(new Vector4(0.6f, 6f, 1f, 0f), constants.Split);
        Assert.Equal(new Vector4(0f, 0.5f, 2f, 0f), constants.SplitColor);
    }

    [Fact]
    public void A_split_with_its_line_at_the_right_edge_or_broken_draws_no_second_picture()
    {
        var closed = new SplitSettings { Edge = 1f, DividerWidth = 4f };
        var broken = new SplitSettings { Edge = float.NaN, DividerWidth = 4f };

        Assert.Equal(Vector4.Zero, TransitionConstants.From(new ScreenTransition(), closed).Split);
        Assert.Equal(Vector4.Zero, TransitionConstants.From(new ScreenTransition(), broken).Split);
        Assert.Equal(Vector4.Zero, TransitionConstants.From(new ScreenTransition()).Split);
    }

    [Fact]
    public void A_line_at_the_left_edge_shows_the_second_camera_alone_and_a_negative_width_draws_none()
    {
        var split = new SplitSettings { Edge = -0.5f, DividerWidth = -3f };

        var constants = TransitionConstants.From(new ScreenTransition(), split);

        Assert.Equal(new Vector4(0f, 0f, 1f, 0f), constants.Split);
    }
}
