using System.Numerics;
using Super.Testing;
using Super.Tests.SceneFiles;

namespace Super.Tests;

public class EffectFileTests
{
    /// <summary>The puff of dust under the fox's paws in examples/Fox, as code builds it.</summary>
    private static readonly ParticleEffect StepDust = new ParticleEffect().Add(new ParticleEmitter(count: 8, lifetime: 1f)
        .FromDisc(0.05f)
        .Outward(0.45f)
        .Velocity(new Vector3(0f, 0.12f, 0f))
        .Drag(3f)
        .Gravity(new Vector3(0f, 0.08f, 0f))
        .Color(new Vector3(0.62f, 0.52f, 0.38f), new Vector3(0.55f, 0.5f, 0.42f))
        .Opacity(0.4f)
        .Fade(0.1f, 0.6f)
        .Size(0.06f, 0.26f));

    private const string StepDustFile = """
        {
          // The same, as a file writes it.
          "emitters": [
            {
              "count": 8,
              "lifetime": 1,
              "fromDisc": 0.05,
              "outward": 0.45,
              "velocity": [0, 0.12, 0],
              "drag": 3,
              "gravity": [0, 0.08, 0],
              "color": [[0.62, 0.52, 0.38], [0.55, 0.5, 0.42]],
              "opacity": 0.4,
              "fade": [0.1, 0.6],
              "size": [0.06, 0.26],
            },
          ],
        }
        """;

    private static ParticleEffect Read(string json) => new Content(new MemoryContent { ["effects/puff.json"] = json }).Effect("effects/puff.json");

    private static IReadOnlyList<string> Mistakes(string json) => Assert.Throws<ContentException>(() => Read(json)).Problems;

    [Fact]
    public void The_file_and_the_builder_make_the_same_effect()
    {
        var read = Read(StepDustFile);

        Assert.Equal(StepDust.ToString(), read.ToString());
        Assert.Equal(StepDust.Duration, read.Duration);
    }

    [Fact]
    public void An_emitter_can_start_later_and_to_one_side_and_a_value_picks_the_overload_it_fits()
    {
        var expected = new ParticleEffect()
            .Add(new ParticleEmitter(3, 2f, 0.1f).Gravity(9.8f, 0.2f).Size(1f, 2f, Easing.In).Cone(Vector3.UnitY, 0.5f, 4f), delay: 1.5f, offset: new Vector3(1f, 0f, 2f))
            .Add(new ParticleEmitter(1, 1f).Color(new Vector3(1f, 0f, 0f)).Simulated().Rate(20f));

        var read = Read("""
            {
              "emitters": [
                { "count": 3, "lifetime": 2, "lifetimeSpread": 0.1, "delay": 1.5, "offset": [1, 0, 2], "gravity": [9.8, 0.2], "size": [1, 2, "in"], "cone": [[0, 1, 0], 0.5, 4] },
                { "count": 1, "lifetime": 1, "color": [1, 0, 0], "simulated": [], "rate": 20 }
              ]
            }
            """);

        Assert.Equal(expected.ToString(), read.ToString());
        Assert.Equal(expected.Duration, read.Duration);
    }

    [Fact]
    public void A_lifetime_spread_makes_the_longest_life_that_much_longer()
    {
        // 2 seconds, and up to half as long again.
        Assert.Equal(3f, Read("""{ "emitters": [ { "count": 1, "lifetime": 2, "lifetimeSpread": 0.5 } ] }""").Duration);
    }

    [Fact]
    public void Naming_it_again_gives_the_same_one()
    {
        var content = new Content(new MemoryContent { ["effects/puff.json"] = StepDustFile });

        Assert.Same(content.Effect("effects/puff.json"), content.Effect("effects/puff.json"));
    }

    [Fact]
    public void An_unknown_key_is_a_content_error_naming_the_file_and_the_key_and_what_there_is()
    {
        string mistake = Assert.Single(Mistakes("""{ "emitters": [{ "count": 1, "lifetime": 1 }, { "count": 1, "lifetime": 1, "sparkly": 2 }] }"""));

        Assert.StartsWith("effects/puff.json: emitters[1].sparkly: An emitter has no sparkly. It can have: count, lifetime, lifetimeSpread, delay, offset, attract, bounce, ", mistake);
        Assert.Contains(", fromDisc, ", mistake);
    }

    [Fact]
    public void A_value_that_fits_no_overload_says_what_the_method_takes()
    {
        string mistake = Assert.Single(Mistakes("""{ "emitters": [{ "count": 1, "lifetime": 1, "fade": "slowly" }] }"""));

        Assert.Equal("effects/puff.json: emitters[0].fade: \"slowly\" doesn't fit. It takes (fadeIn, fadeOut): one value for the first, or a list of them in order.", mistake);
    }

    [Fact]
    public void A_missing_count_and_a_value_the_emitter_refuses_are_both_reported()
    {
        var mistakes = Mistakes("""{ "emitters": [{ "lifetime": 1 }, { "count": 1, "lifetime": 1, "drag": -1 }] }""");

        Assert.Equal(2, mistakes.Count);
        Assert.Equal("effects/puff.json: emitters[0]: An emitter needs a count.", mistakes[0]);
        Assert.StartsWith("effects/puff.json: emitters[1].drag: ", mistakes[1]);
    }

    [Fact]
    public void A_file_that_is_not_json_names_its_line()
    {
        string mistake = Assert.Single(Mistakes("{\n \"emitters\": [\n oops ] }"));

        // The cook reads every data file as JSON first, and this is how it names the place.
        Assert.Contains("effects/puff.json(3)", mistake);
    }

    [Fact]
    public void A_name_with_no_file_is_a_content_error()
    {
        var error = Assert.Throws<ContentException>(() => new Content(new MemoryContent()).Effect("effects/none.json"));

        Assert.Contains("effects/none.json", error.Message);
    }

    [Fact]
    public void A_burst_in_a_scene_file_plays_and_goes()
    {
        var files = new MemoryContent
        {
            ["effects/puff.json"] = StepDustFile,
            ["scenes/room.scene"] = """{ "entities": { "puff": { "tag": "puff", "transform": {}, "burst": { "effect": "effects/puff.json" } } } }""",
        };
        using var stage = new SceneStage(files);
        stage.Open("room");

        Assert.Same(stage.Content.Effect("effects/puff.json"), stage.World.Get<Burst>(stage["puff"]).Effect);

        // It lasts its lifetime and the spread on top, 1.3 seconds, and is gone after two.
        stage.Run.Ticks(stage.Run.Time.TicksPerSecond);
        Assert.Single(stage.All("puff"));
        stage.Run.Ticks(stage.Run.Time.TicksPerSecond);
        Assert.Empty(stage.All("puff"));
    }

    [Fact]
    public void An_emitter_in_a_scene_file_names_its_effect_and_how_often()
    {
        var files = new MemoryContent
        {
            ["effects/puff.json"] = StepDustFile,
            ["scenes/room.scene"] = """{ "entities": { "torch": { "tag": "torch", "transform": {}, "emitter": { "effect": "effects/puff.json", "every": 0.5 } } } }""",
        };
        using var stage = new SceneStage(files);
        stage.Open("room");

        Assert.Equal(new Emitter(stage.Content.Effect("effects/puff.json"), 0.5f), stage.World.Get<Emitter>(stage["torch"]));
    }
}
