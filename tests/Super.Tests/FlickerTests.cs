using System.Numerics;
using Super.Testing;
using Super.Tests.SceneFiles;

namespace Super.Tests;

public class FlickerTests
{
    private static readonly Vector3 Warm = new(4f, 2f, 1f);

    private readonly World _world = new();
    private readonly View _view = new();

    /// <summary>The colours the world's lights are drawn with at this many seconds on screen, by entity.</summary>
    private Dictionary<int, Vector3> DrawnAt(float seconds)
    {
        // The second tick of ticks this long, all the way to the next, shows exactly this time.
        _view.Begin(1f, tick: 1, tickSeconds: seconds);
        WorldFrame.Describe(_view, _world);
        return _view.Lights.DrawnLights.ToArray().ToDictionary(light => light.Key, light => light.Radiance);
    }

    private static void AssertNear(Vector3 expected, Vector3 actual) =>
        Assert.True(Vector3.Distance(expected, actual) < 1e-4f, $"Expected {expected}, got {actual}.");

    [Fact]
    public void A_flicker_wavers_the_drawn_light_round_its_own_colour()
    {
        // A depth of a half at pi radians a second from phase 0: a quarter turn at half a second, three quarters at one and a half.
        var candle = _world.Spawn(new PointLight(Vector3.Zero, Warm, 5f), new Flicker(Depth: 0.5f, Speed: MathF.PI, Phase: 0f));

        AssertNear(Warm * 1.5f, DrawnAt(0.5f)[candle.Id]);
        AssertNear(Warm * 0.5f, DrawnAt(1.5f)[candle.Id]);
        AssertNear(Warm, DrawnAt(2f)[candle.Id]);
    }

    [Fact]
    public void The_light_itself_is_left_as_it_was()
    {
        var candle = _world.Spawn(new PointLight(Vector3.Zero, Warm, 5f), new Flicker(Depth: 0.5f, Speed: MathF.PI, Phase: 0f));

        DrawnAt(0.5f);

        Assert.Equal(Warm, _world.Get<PointLight>(candle).Color);
    }

    [Fact]
    public void A_light_without_a_flicker_is_drawn_as_it_is()
    {
        var lamp = _world.Spawn(new PointLight(Vector3.Zero, Warm, 5f));

        Assert.Equal(Warm, DrawnAt(0.5f)[lamp.Id]);
    }

    [Fact]
    public void A_spot_light_flickers_too()
    {
        var torch = _world.Spawn(
            new SpotLight(Vector3.Zero, Vector3.UnitZ, Warm, 10f) { InnerAngle = 0.2f, OuterAngle = 0.4f },
            new Flicker(Depth: 0.5f, Speed: MathF.PI, Phase: 0f));

        AssertNear(Warm * 1.5f, DrawnAt(0.5f)[torch.Id]);
    }

    [Fact]
    public void A_ripple_goes_on_top_at_its_own_speed_and_phase()
    {
        // No slow waver, and a ripple of a fifth at pi radians a second that starts a quarter turn in.
        var flicker = new Flicker(Depth: 0f, Phase: 0f, Ripple: 0.2f, RippleSpeed: MathF.PI, RipplePhase: MathF.PI / 2f);

        Assert.Equal(1.2f, flicker.At(0f), 1e-5f);
        Assert.Equal(1f, flicker.At(0.5f), 1e-5f);
        Assert.Equal(0.8f, flicker.At(1f), 1e-5f);
    }

    [Fact]
    public void A_flicker_stays_within_its_depth_and_ripple_of_the_light_and_reaches_both_ends()
    {
        var flicker = new Flicker(Depth: 0.3f, Speed: 8f, Phase: 1f, Ripple: 0.1f, RippleSpeed: 23f);
        var levels = Enumerable.Range(0, 2000).Select(i => flicker.At(i * 0.01f)).ToArray();

        Assert.All(levels, level => Assert.InRange(level, 0.6f - 1e-5f, 1.4f + 1e-5f));
        Assert.True(levels.Min() < 0.65f, $"The dimmest was {levels.Min()}.");
        Assert.True(levels.Max() > 1.35f, $"The brightest was {levels.Max()}.");
    }

    [Fact]
    public void A_flicker_deeper_than_the_light_stops_at_dark()
    {
        // Three quarters of a turn in, a depth of 3 would take the light to -2.
        var flicker = new Flicker(Depth: 3f, Speed: MathF.PI, Phase: 0f);

        Assert.Equal(0f, flicker.At(1.5f));
    }

    [Fact]
    public void Two_entities_flicker_out_of_step_unless_they_share_a_phase()
    {
        var first = _world.Spawn(new PointLight(Vector3.Zero, Warm, 5f), new Flicker(Depth: 0.5f, Ripple: 0.2f));
        var second = _world.Spawn(new PointLight(Vector3.Zero, Warm, 5f), new Flicker(Depth: 0.5f, Ripple: 0.2f));
        var third = _world.Spawn(new PointLight(Vector3.Zero, Warm, 5f), new Flicker(Depth: 0.5f, Phase: 2f));
        var fourth = _world.Spawn(new PointLight(Vector3.Zero, Warm, 5f), new Flicker(Depth: 0.5f, Phase: 2f));

        var drawn = DrawnAt(0.37f);

        Assert.True(Vector3.Distance(drawn[first.Id], drawn[second.Id]) > 0.05f, $"Both were {drawn[first.Id]}.");
        Assert.Equal(drawn[third.Id], drawn[fourth.Id]);
    }

    [Fact]
    public void It_reads_from_a_scene_file()
    {
        var files = new MemoryContent
        {
            ["scenes/room.scene"] = """
                {
                  "entities": {
                    "candle": { "tag": "candle", "pointLight": { "color": [4, 2, 1], "range": 5 }, "flicker": { "depth": 0.5, "ripple": 0.1 } },
                    "torch": { "tag": "torch", "pointLight": { "color": [4, 2, 1], "range": 5 }, "flicker": { "phase": 2, "ripplePhase": 3 } }
                  }
                }
                """,
        };
        using var stage = new SceneStage(files);
        stage.Open("room");

        Assert.Equal(new Flicker(Depth: 0.5f, Ripple: 0.1f), stage.World.Get<Flicker>(stage["candle"]));
        Assert.Equal(new Flicker(Phase: 2f, RipplePhase: 3f), stage.World.Get<Flicker>(stage["torch"]));
    }
}
