using System.Numerics;
using Rendition;
using Rendition.Passes;

namespace Super.Tests;

/// <summary>
/// Puddles: which surfaces are under the water, which are damp above it, and how the view's
/// water level reaches the frame block that surface_puddles.glsl reads.
/// </summary>
public class PuddleTests
{
    private const float Tolerance = 1e-5f;

    // The tests of Wetness and SurfaceHeight only hold for the game if surface_puddles.glsl does the
    // same sums, and there is no GPU in the tests to run it on. So these read the shader's
    // source and check its sums and constants are the ones Puddles.cs works with.
    [Fact]
    public void The_shaders_shore_and_ripples_are_the_ones_Puddles_uses()
    {
        string shader = SurfaceShader();

        Assert.Equal(Rendition.Passes.Puddles.Shore, ShaderConstant(shader, "PUDDLE_SHORE"), Tolerance);
        Assert.Equal(Rendition.Passes.Puddles.RippleAmplitude, ShaderConstant(shader, "RIPPLE_AMPLITUDE"), Tolerance);
    }

    [Theory]
    [InlineData("float surfaceHeight = worldPos.y + (height - 1.0) * heightDepth;")]
    [InlineData("float below = level - surfaceHeight;")]
    [InlineData("float water = clamp(below / PUDDLE_SHORE, 0.0, 1.0);")]
    [InlineData("float damp = band > 0.0 ? clamp(1.0 + below / band, 0.0, 1.0) : (below > 0.0 ? 1.0 : 0.0);")]
    public void The_shader_works_out_the_wetness_as_Puddles_does(string line)
    {
        string applyPuddles = ShaderFunction(SurfaceShader(), "void applyPuddles(");

        Assert.Contains(line, applyPuddles);
    }

    [Fact]
    public void The_shaders_water_reflects_what_Puddles_says_straight_on()
    {
        Assert.Equal(Rendition.Passes.Puddles.WaterF0, ShaderConstant(Shader("common.glsl"), "WATER_F0"), Tolerance);
    }

    // The lighting sets water's f0 and dims its colour by the share the reflection leaves, so its
    // body shows only through the light the reflection doesn't take, as WaterBody works it out.
    [Theory]
    [InlineData("f0 = vec3(WATER_F0);")]
    [InlineData("baseColor *= 1.0 - fresnelSchlick(nDotV, f0);")]
    public void The_lighting_shows_the_waters_body_only_where_it_doesnt_reflect(string line)
    {
        // The water block is the first one after f0 is declared, found without the lines checked,
        // so each line can be missing on its own.
        string lighting = Shader("lighting.frag");
        int f0 = lighting.IndexOf("vec3 f0 = ", StringComparison.Ordinal);
        Assert.True(f0 >= 0, "lighting.frag declares no f0.");
        int water = lighting.IndexOf("if (water) {", f0, StringComparison.Ordinal);
        Assert.True(water >= 0, "lighting.frag has no water block after f0.");
        int end = lighting.IndexOf('}', water);

        Assert.Contains(line, lighting[water..end]);
    }

    [Fact]
    public void Water_seen_straight_down_reflects_two_percent()
    {
        Assert.Equal(0.02f, Rendition.Passes.Puddles.WaterFresnel(1f), Tolerance);
        Assert.Equal(0.98f, Rendition.Passes.Puddles.WaterBody(1f), Tolerance);
    }

    // A standing eye sees a puddle a few metres off at about 75 degrees from straight down,
    // where cos is 0.25: 0.02 + 0.98 * 0.75^5 = 0.02 + 0.98 * 0.2373046875 = 0.2525586.
    [Fact]
    public void Water_seen_from_a_standing_eye_reflects_a_quarter()
    {
        Assert.Equal(0.2525586f, Rendition.Passes.Puddles.WaterFresnel(0.25f), Tolerance);
        Assert.Equal(0.7474414f, Rendition.Passes.Puddles.WaterBody(0.25f), Tolerance);
    }

    [Fact]
    public void Water_seen_at_grazing_reflects_everything_and_shows_no_body()
    {
        Assert.Equal(1f, Rendition.Passes.Puddles.WaterFresnel(0f), Tolerance);
        Assert.Equal(0f, Rendition.Passes.Puddles.WaterBody(0f), Tolerance);
    }

    private static string SurfaceShader() => Shader("surface_puddles.glsl");

    private static string Shader(string name)
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            string path = Path.Combine(folder.FullName, "src", "Rendition", "Shaders", name);
            if (File.Exists(path))
            {
                return File.ReadAllText(path).Replace("\r\n", "\n");
            }
        }

        throw new FileNotFoundException($"src/Rendition/Shaders/{name} isn't in any folder above the tests.");
    }

    private static float ShaderConstant(string shader, string name)
    {
        var match = System.Text.RegularExpressions.Regex.Match(shader, $@"const float {name} = ([0-9.eE+-]+);");
        Assert.True(match.Success, $"The shader has no const float {name}.");
        return float.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
    }

    // The function's body, from its signature to the first closing brace at the start of a line.
    private static string ShaderFunction(string shader, string signature)
    {
        int start = shader.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"surface_puddles.glsl has no {signature}.");
        int end = shader.IndexOf("\n}", start, StringComparison.Ordinal);
        Assert.True(end > start, $"{signature} in surface_puddles.glsl never closes.");
        return shader[start..end];
    }

    [Fact]
    public void Below_the_level_is_water()
    {
        var (water, damp) = Rendition.Passes.Puddles.Wetness(surfaceHeight: -0.02f, level: 0f, band: 0.08f);

        Assert.Equal(1f, water, Tolerance);
        Assert.Equal(1f, damp, Tolerance);
    }

    [Fact]
    public void Half_a_band_up_is_half_damp()
    {
        // 4 cm above the water with an 8 cm band: half way from the waterline to dry.
        var (water, damp) = Rendition.Passes.Puddles.Wetness(surfaceHeight: 0.04f, level: 0f, band: 0.08f);

        Assert.Equal(0f, water, Tolerance);
        Assert.Equal(0.5f, damp, Tolerance);
    }

    [Fact]
    public void Above_the_band_is_dry()
    {
        var (water, damp) = Rendition.Passes.Puddles.Wetness(surfaceHeight: 0.1f, level: 0f, band: 0.08f);

        Assert.Equal(0f, water, Tolerance);
        Assert.Equal(0f, damp, Tolerance);
    }

    [Fact]
    public void A_groove_in_a_high_wall_never_floods()
    {
        // The bottom of a 3 cm groove in a wall 2 m up still lies 1.97 m above the water.
        float surface = Rendition.Passes.Puddles.SurfaceHeight(worldY: 2f, height: 0f, heightDepth: 0.03f);
        var (water, damp) = Rendition.Passes.Puddles.Wetness(surface, level: 0f, band: 0.08f);

        Assert.Equal(1.97f, surface, Tolerance);
        Assert.Equal(0f, water, Tolerance);
        Assert.Equal(0f, damp, Tolerance);
    }

    [Fact]
    public void A_groove_sits_below_its_face()
    {
        // Mud whose face is 1 cm above the water: a pixel at the top of the height map stays dry
        // of water, but one at the bottom of its 3 cm hollows lies 2 cm under it.
        Assert.Equal(0.01f, Rendition.Passes.Puddles.SurfaceHeight(worldY: 0.01f, height: 1f, heightDepth: 0.03f), Tolerance);
        Assert.Equal(-0.02f, Rendition.Passes.Puddles.SurfaceHeight(worldY: 0.01f, height: 0f, heightDepth: 0.03f), Tolerance);
        Assert.Equal(-0.005f, Rendition.Passes.Puddles.SurfaceHeight(worldY: 0.01f, height: 0.5f, heightDepth: 0.03f), Tolerance);
    }

    [Theory]
    [InlineData(-0.01f)]
    [InlineData(float.NaN)]
    public void A_negative_or_NaN_band_is_refused(float band)
    {
        var view = new View();
        view.Begin(0f);

        var error = Assert.Throws<ArgumentOutOfRangeException>(() => view.Surroundings.Puddles(-0.045f, band));

        Assert.StartsWith("The damp band above the water must be 0 or more metres, and 0 leaves no damp band.", error.Message);
        Assert.Equal("band", error.ParamName);
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void A_level_that_is_not_a_finite_number_is_refused(float level)
    {
        var view = new View();
        view.Begin(0f);

        var error = Assert.Throws<ArgumentOutOfRangeException>(() => view.Surroundings.Puddles(level));

        Assert.StartsWith("The water level must be a height in metres.", error.Message);
        Assert.Equal("level", error.ParamName);
    }

    [Fact]
    public void No_band_leaves_only_the_water()
    {
        Assert.Equal((1f, 1f), Rendition.Passes.Puddles.Wetness(surfaceHeight: -0.01f, level: 0f, band: 0f));
        Assert.Equal((0f, 0f), Rendition.Passes.Puddles.Wetness(surfaceHeight: 0.001f, level: 0f, band: 0f));
    }

    [Fact]
    public void Rain_reaches_the_frame_only_when_puddles_are_enabled()
    {
        var view = new View();
        view.Begin(0f);
        view.Surroundings.Puddles(0f, 0.08f, 0.7f);
        var settings = view.Surroundings.PuddleSettings;
        Assert.Equal(0.7f, Rendition.Passes.Puddles.Pack(settings, RenderEffects.None).W);
        Assert.Equal(Vector4.Zero, Rendition.Passes.Puddles.Pack(settings, RenderEffects.Puddles));
        Assert.Throws<ArgumentOutOfRangeException>(() => view.Surroundings.Puddles(0f, 0f, float.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => view.Surroundings.Puddles(0f, 0f, 1.1f));
    }

    [Fact]
    public void The_level_and_band_reach_the_view_and_a_new_frame_starts_dry()
    {
        var view = new View();
        view.Begin(0f);
        Assert.Null(view.Surroundings.PuddleSettings);

        view.Surroundings.Puddles(-0.045f);
        Assert.Equal(new PuddleSettings(-0.045f, 0.08f), view.Surroundings.PuddleSettings);

        view.Surroundings.Puddles(0.2f, 0.03f);
        Assert.Equal(new PuddleSettings(0.2f, 0.03f), view.Surroundings.PuddleSettings);

        view.Begin(0f);
        Assert.Null(view.Surroundings.PuddleSettings);
    }

    [Fact]
    public void Pack_marks_the_puddles_on_and_none_or_switched_off_is_all_zero()
    {
        var settings = new PuddleSettings(-0.045f, 0.08f);

        Assert.Equal(new Vector4(-0.045f, 0.08f, 1f, 0f), Rendition.Passes.Puddles.Pack(-0.045f, 0.08f));
        Assert.Equal(new Vector4(-0.045f, 0.08f, 1f, 0f), Rendition.Passes.Puddles.Pack(settings, RenderEffects.None));
        Assert.Equal(Vector4.Zero, Rendition.Passes.Puddles.Pack(null, RenderEffects.None));
        Assert.Equal(Vector4.Zero, Rendition.Passes.Puddles.Pack(settings, RenderEffects.Puddles));

        // Other effects off leave the puddles alone.
        Assert.Equal(new Vector4(-0.045f, 0.08f, 1f, 0f), Rendition.Passes.Puddles.Pack(settings, RenderEffects.All & ~RenderEffects.Puddles));
    }
}
