using System.Numerics;
using System.Text.Json.Nodes;
using Rendition;
using Super.Testing;

namespace Super.Tests.SceneFiles;

/// <summary>The components and fields of Super that a scene file writes its own way, each against what code would build.</summary>
public class SceneCoreComponentTests
{
    private const string SmallSize = """{ "rules": [{ "match": "*.material.*", "material": { "size": 16 } }] }""";

    private const string Plain = "using Super.Materials; public sealed class Plain : MaterialGraph { public override Material Build() => new Material(); }";

    private const string Cube = "LUT_3D_SIZE 2\n0 0 0\n1 0 0\n0 1 0\n1 1 0\n0 0 1\n1 0 1\n0 1 1\n1 1 1\n";

    /// <summary>A room with one entity tagged thing, which has these components, and the content the tests name.</summary>
    private static SceneStage Stage(string components) => Room($"{{ \"thing\": {{ \"tag\": \"thing\", {components} }} }}");

    private static MemoryContent Files(string entities)
    {
        var files = new MemoryContent
        {
            ["cook.json"] = SmallSize,
            ["plain.material.cs"] = Plain,
            ["scenes/room.scene"] = $"{{ \"entities\": {entities} }}",
        };
        files.Add("grades/dusk.cube", System.Text.Encoding.UTF8.GetBytes(Cube));
        files.Add("textures/paper.png", Ui.ImageTests.Png(2, 2));
        files.Add("skies/grey.hdr", TestHdr.Make(8, 4, (_, _) => new Vector3(0.1f)));
        return files;
    }

    private static SceneStage Room(string entities)
    {
        var stage = new SceneStage(Files(entities));
        stage.Open("room");
        return stage;
    }

    private static T Read<T>(string components)
        where T : struct
    {
        using var stage = Stage(components);
        return stage.World.Get<T>(stage["thing"]);
    }

    private static string Mistake(string components) => Assert.Single(SceneStage.Mistakes(Files($"{{ \"thing\": {{ {components} }} }}")));

    [Fact]
    public void A_decal_names_its_material()
    {
        using var stage = Stage(""" "decal": { "material": "plain.material.cs", "blend": { "normal": 0 } } """);

        var decal = stage.World.Get<Decal>(stage["thing"]);

        Assert.Same(stage.Content.Surface("plain.material.cs"), decal.Material);
        Assert.Equal(new DecalBlend(Normal: 0f), decal.Blend);
    }

    [Fact]
    public void A_ghost_has_a_colour_and_is_solid_unless_the_file_says()
    {
        Assert.Equal(new Ghost(new Vector3(1f, 0f, 0.5f)), Read<Ghost>(""" "ghost": { "color": [1, 0, 0.5] } """));
        Assert.Equal(new Ghost(new Vector3(0f, 1f, 0f), 0.25f), Read<Ghost>(""" "ghost": { "color": [0, 1, 0], "opacity": 0.25 } """));
    }

    [Fact]
    public void An_ambience_zone_is_a_box_with_a_size_or_a_ball_with_a_radius()
    {
        Assert.Equal(AmbienceZone.Box(new Vector3(4f, 2f, 6f), 1.5f), Read<AmbienceZone>(""" "ambienceZone": { "size": [4, 2, 6], "fade": 1.5 } """));
        Assert.Equal(AmbienceZone.Sphere(3f, 0f) with { Priority = 2 }, Read<AmbienceZone>(""" "ambienceZone": { "radius": 3, "priority": 2 } """));
    }

    [Fact]
    public void An_ambience_in_a_zone_is_silent_outside_it()
    {
        using var stage = Stage(""" "transform": { "position": [10, 0, 0] }, "ambienceZone": { "radius": 2, "fade": 2 } """);

        float Heard(float x) => AmbienceZoneWeights.Of(stage.World, stage["thing"], new Vector3(x, 0f, 0f), 1f).Weight;

        // Inside the ball it's whole, a metre into the two-metre fade it's half, and past the fade it's gone.
        Assert.Equal(1f, Heard(11f));
        Assert.Equal(0.5f, Heard(13f));
        Assert.Equal(0f, Heard(15f));
        Assert.Equal(0f, Heard(0f));
    }

    [Fact]
    public void An_ambience_zone_with_both_shapes_or_neither_or_a_size_below_zero_is_a_mistake()
    {
        Assert.Equal("scenes/room.scene:1: thing ambienceZone: an ambience zone needs a size or a radius, and not both", Mistake(""" "ambienceZone": { "fade": 1 } """));
        Assert.Equal("scenes/room.scene:1: thing ambienceZone: an ambience zone needs a size or a radius, and not both", Mistake(""" "ambienceZone": { "radius": 1, "size": [1, 1, 1] } """));
        Assert.Equal("scenes/room.scene:1: thing ambienceZone: An ambience zone's radius must be 0 or more, not -1.", Mistake(""" "ambienceZone": { "radius": -1 } """));
    }

    [Fact]
    public void An_entity_scoped_to_a_state_by_name_goes_when_that_state_ends()
    {
        using var stage = Room("""{ "house": { "tag": "house", "scopedTo": { "state": "House" } }, "garden": { "tag": "garden", "scopedTo": { "state": "Outside" } } }""");
        var (house, garden) = (stage["house"], stage["garden"]);
        var screens = stage.Run.States<ScopedTests.Screen>();
        screens.Set(ScopedTests.Screen.House);
        stage.Run.Ticks(1);
        Assert.True(stage.World.IsAlive(house));

        screens.Set(ScopedTests.Screen.Outside);
        stage.Run.Ticks(1);

        Assert.False(stage.World.IsAlive(house));
        Assert.True(stage.World.IsAlive(garden));
    }

    [Fact]
    public void A_camera_that_draws_to_a_picture_gets_one_of_the_size_written()
    {
        var draws = Read<DrawsTo>(""" "drawsTo": { "picture": [64, 32], "quality": "low", "every": 3, "onDemand": true } """);

        Assert.Equal((64, 32), (draws.Picture.Image.Width, draws.Picture.Image.Height));
        Assert.Equal((PictureQuality.Low, 3, true), (draws.Quality, draws.Every, draws.OnDemand));
    }

    [Fact]
    public void A_picture_must_be_a_whole_number_of_pixels_each_way()
    {
        Assert.Contains("A picture's width and height must be whole numbers of pixels, 1 or more.", Mistake(""" "drawsTo": { "picture": [64, 0] } """));
        Assert.Contains("A picture's width and height must be whole numbers of pixels, 1 or more.", Mistake(""" "drawsTo": { "picture": [1.5, 8] } """));
        Assert.Contains("A picture must be its width and height in pixels, such as [256, 256].", Mistake(""" "drawsTo": { "picture": "big" } """));
    }

    [Fact]
    public void A_child_rides_a_bone_of_the_entity_it_sits_under()
    {
        using var stage = Room("""
            {
              "fox": {
                "tag": "fox",
                "children": {
                  "stick": { "tag": "stick", "parent": { "bone": "mouth" } },
                  "shadow": { "tag": "shadow" }
                }
              }
            }
            """);

        Assert.Equal(new Parent(stage["fox"], "mouth"), stage.World.Get<Parent>(stage["stick"]));
        Assert.Equal(new Parent(stage["fox"]), stage.World.Get<Parent>(stage["shadow"]));
    }

    [Fact]
    public void A_bone_on_an_entity_with_nothing_above_it_is_left_out()
    {
        using var stage = Stage(""" "parent": { "bone": "mouth" } """);

        Assert.False(stage.World.Has<Parent>(stage["thing"]));
    }

    /// <summary>A model as a file writes it, read over content whose hero has a body, a head and a spear.</summary>
    private static Model Hero(string json)
    {
        var content = new Content(new MeshMaskContentTests.ModelFiles("hero.glb", MeshMaskContentTests.Model("body", "head", "spear"), streamOnly: false));
        var components = content.Data.Scenes.Components;
        Assert.True(components.Types.TryGet("model", out var model));
        return (Model)components.Make(model, JsonNode.Parse(json)!.AsObject());
    }

    [Fact]
    public void A_model_draws_only_the_meshes_the_file_names()
    {
        var mask = Hero("""{ "value": "hero.glb", "meshes": ["head", "spear"] }""").Meshes!;

        Assert.Equal([false, true, true], Enumerable.Range(0, mask.Count).Select(mask.Shows));
    }

    [Fact]
    public void A_mesh_the_model_does_not_have_is_a_mistake_that_names_it()
    {
        // The scene reader reports an ArgumentException as the file's mistake, at the component.
        var wrong = Assert.Throws<ArgumentException>(() => Hero("""{ "value": "hero.glb", "meshes": ["helmet"] }"""));

        Assert.Contains("helmet", wrong.Message);
        Assert.Contains("body, head, spear", wrong.Message);
        Assert.Contains(
            "A model's meshes must be a list of names",
            Assert.Throws<System.Text.Json.JsonException>(() => Hero("""{ "value": "hero.glb", "meshes": "head" }""")).Message);
    }

    [Fact]
    public void A_sky_names_its_picture_and_a_finish_its_colour_table()
    {
        using var stage = Stage(""" "sky": { "settings": { "image": "skies/grey.hdr" } }, "finish": { "settings": { "grade": { "lut": "grades/dusk.cube" } } } """);

        Assert.Same(stage.Content.Sky("skies/grey.hdr"), stage.World.Get<Sky>(stage["thing"]).Settings.Image);
        Assert.Equal(stage.Content.Lut("grades/dusk.cube"), stage.World.Get<Finish>(stage["thing"]).Settings.Grade.Lut);
    }

    [SceneComponent]
    private record struct Shaded(ShaderRef By);

    [Fact]
    public void A_screen_canvas_names_its_picture_and_a_shader_is_its_name()
    {
        using var stage = Stage(""" "finish": { "settings": { "screen": { "canvas": "textures/paper.png" } } }, "shaded": { "by": "terrain" } """);

        Assert.Equal((TextureHandle)stage.Content.Texture("textures/paper.png"), stage.World.Get<Finish>(stage["thing"]).Settings.Screen.Canvas);
        Assert.Equal(stage.Content.Shader("terrain"), stage.World.Get<Shaded>(stage["thing"]).By);
        Assert.NotEqual(stage.Content.Shader("glow"), stage.World.Get<Shaded>(stage["thing"]).By);
    }

    [Fact]
    public void A_sky_picture_that_is_not_cooked_is_a_mistake_that_names_it()
    {
        Assert.Contains("skies/meadow.hdr", Mistake(""" "sky": { "settings": { "image": "skies/meadow.hdr" } } """));
        Assert.Contains("A sky's picture must be the name of its file", Mistake(""" "sky": { "settings": { "image": 3 } } """));
    }

    [Fact]
    public void The_schema_says_what_kind_of_file_each_name_is()
    {
        var content = new Content(new MemoryContent { ["scenes/none.scene"] = """{ "entities": {} }""" });
        var components = JsonNode.Parse(SceneSchema.Text(content.Data.Scenes.Components, []))!["$defs"]!["components"]!;

        string Kind(JsonNode field) => (field["anyOf"]?[1] ?? field)["x-super"]!["kind"]!.GetValue<string>();
        JsonNode Fields(JsonNode component) => (component["anyOf"]?[1] ?? component)["properties"]!;

        Assert.Equal("surface", Kind(Fields(components["decal"]!)["material"]!));
        Assert.Equal("sky", Kind(Fields(Fields(components["sky"]!)["settings"]!)["image"]!));
    }
}
