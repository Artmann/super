using System.Numerics;

namespace Rendition.Gpu.Tests;

// A surface shader can take a share of the suns' and the sky's light, and of the suns' shadows, with takeDaylight, and
// a share of the suns' light alone with takeSunlight. The point and spot lights stay whole, and fade by the daylight
// that is left. The capture from above is tested in OverheadCaptureGpuTests.
[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class SurfaceDaylightGpuTests(GpuFixture gpu) : IDisposable
{
    private const int Size = 256;
    private const float Middle = 0.5f;

    private static readonly DirectionalLight[] Sun = [new() { Direction = Vector3.UnitZ, Radiance = new Vector3(2f) }];

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rendition-daylight-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void A_surface_takes_the_share_of_the_sun_it_asks_for_and_all_of_a_local_light()
    {
        int errors = gpu.ValidationErrors;
        using var wall = TestWall.Facing(gpu);
        var all = gpu.Renderer.Assets.CreateMaterial(Wall(Shader("all", "")));
        var half = gpu.Renderer.Assets.CreateMaterial(Wall(Shader("half", "takeDaylight(0.5, 1.0);")));
        var none = gpu.Renderer.Assets.CreateMaterial(Wall(Shader("none", "takeDaylight(0.0, 1.0);")));
        try
        {
            LocalLight[] lamp = [LightFalloffGpuTests.Light()];
            float dark = AssertTakesItsShareOfTheSun(wall, all, half, none);

            // The lamp lights it the same whatever it takes of the daylight.
            TestPixels.AssertNear(Middle3(Shade(wall, all, [], lamp)), Middle3(Shade(wall, none, [], lamp)), 2f, "a wall under a lamp, taking all of the daylight and none of it");
            Assert.True(Brightness(Shade(wall, none, [], lamp)) - dark > 20f, "The lamp should light a wall that takes no daylight.");
            Assert.Equal(errors, gpu.ValidationErrors);
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMaterial(all);
            gpu.Renderer.Assets.DestroyMaterial(half);
            gpu.Renderer.Assets.DestroyMaterial(none);
        }
    }

    [Fact]
    public void A_lamp_fades_by_the_daylight_the_surface_is_left_with()
    {
        int errors = gpu.ValidationErrors;
        using var wall = TestWall.Facing(gpu);
        var all = gpu.Renderer.Assets.CreateMaterial(Wall(Shader("fade-all", "")));
        var none = gpu.Renderer.Assets.CreateMaterial(Wall(Shader("fade-none", "takeDaylight(0.0, 1.0);")));
        var noSun = gpu.Renderer.Assets.CreateMaterial(Wall(Shader("fade-no-sun", "takeSunlight(0.0);")));
        try
        {
            LocalLight[] lamp = [LightFalloffGpuTests.Light()];
            var fade = new LightResponse(default, new LocalLightFade(0f, 0.1f));

            // In all of the sun the lamp is faded out. With none of it the lamp shows as it does in the dark.
            TestPixels.AssertNear(Middle3(Shade(wall, all, Sun, [], fade)), Middle3(Shade(wall, all, Sun, lamp, fade)), 2f, "a sunlit wall with its lamp faded out");
            TestPixels.AssertNear(Middle3(Shade(wall, all, [], lamp, fade)), Middle3(Shade(wall, none, Sun, lamp, fade)), 2f, "a wall that takes no sun, under a lamp, against the lamp in the dark");
            TestPixels.AssertNear(Middle3(Shade(wall, all, [], lamp, fade)), Middle3(Shade(wall, noSun, Sun, lamp, fade)), 2f, "a wall that takes none of the sun alone, under a lamp, against the lamp in the dark");
            Assert.Equal(errors, gpu.ValidationErrors);
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMaterial(all);
            gpu.Renderer.Assets.DestroyMaterial(none);
            gpu.Renderer.Assets.DestroyMaterial(noSun);
        }
    }

    [Fact]
    public void A_surface_takes_the_share_of_the_sky_s_soft_light_it_asks_for()
    {
        int errors = gpu.ValidationErrors;
        using var wall = TestWall.Facing(gpu);
        var all = gpu.Renderer.Assets.CreateMaterial(Wall(Shader("sky-all", "")));
        var half = gpu.Renderer.Assets.CreateMaterial(Wall(Shader("sky-half", "takeDaylight(0.5, 1.0);")));
        var none = gpu.Renderer.Assets.CreateMaterial(Wall(Shader("sky-none", "takeDaylight(0.0, 1.0);")));
        try
        {
            // No sun and no lamp: the sky's soft light is all that falls on the wall. Its reflection of the sky stays.
            float whole = Brightness(UnderSky(wall, all));
            float halved = Brightness(UnderSky(wall, half));
            float left = Brightness(UnderSky(wall, none));
            Assert.True(whole - halved > 8f, $"Half the sky should be dimmer than all of it: {halved:F0} against {whole:F0}.");
            Assert.True(halved - left > 8f, $"None of the sky should be dimmer than half: {left:F0} against {halved:F0}.");
            Assert.Equal(errors, gpu.ValidationErrors);
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMaterial(all);
            gpu.Renderer.Assets.DestroyMaterial(half);
            gpu.Renderer.Assets.DestroyMaterial(none);
        }
    }

    [Fact]
    public void A_surface_takes_the_share_of_the_sun_alone_it_asks_for_and_all_of_the_sky()
    {
        int errors = gpu.ValidationErrors;
        using var wall = TestWall.Facing(gpu);
        var all = gpu.Renderer.Assets.CreateMaterial(Wall(Shader("sun-all", "")));
        var half = gpu.Renderer.Assets.CreateMaterial(Wall(Shader("sun-half", "takeSunlight(0.5);")));
        var none = gpu.Renderer.Assets.CreateMaterial(Wall(Shader("sun-none", "takeSunlight(0.0);")));
        var halfOfHalf = gpu.Renderer.Assets.CreateMaterial(Wall(Shader("sun-half-of-half", "takeDaylight(0.5, 1.0); takeSunlight(0.5);")));
        var quarter = gpu.Renderer.Assets.CreateMaterial(Wall(Shader("sun-quarter", "takeDaylight(0.25, 1.0);")));
        try
        {
            AssertTakesItsShareOfTheSun(wall, all, half, none);

            // It counts on top of the share of the daylight.
            TestPixels.AssertNear(Middle3(Shade(wall, quarter, Sun, [])), Middle3(Shade(wall, halfOfHalf, Sun, [])), 2f, "half of half the sun, against a quarter of it");

            // The sky's soft light is left whole.
            TestPixels.AssertNear(Middle3(UnderSky(wall, all)), Middle3(UnderSky(wall, none)), 2f, "a wall under the sky, taking all of the sun and none of it");
            Assert.Equal(errors, gpu.ValidationErrors);
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMaterial(all);
            gpu.Renderer.Assets.DestroyMaterial(half);
            gpu.Renderer.Assets.DestroyMaterial(none);
            gpu.Renderer.Assets.DestroyMaterial(halfOfHalf);
            gpu.Renderer.Assets.DestroyMaterial(quarter);
        }
    }

    [Fact]
    public void A_surface_that_takes_none_of_the_sun_s_shadows_is_lit_where_one_falls()
    {
        int errors = gpu.ValidationErrors;
        using var wall = TestWall.Facing(gpu);
        var shaded = gpu.Renderer.Assets.CreateMaterial(Wall(Shader("shaded", "")));
        var open = gpu.Renderer.Assets.CreateMaterial(Wall(Shader("open", "takeDaylight(1.0, 0.0);")));
        var between = gpu.Renderer.Assets.CreateMaterial(Wall(Shader("between", "takeDaylight(1.0, 0.5);")));
        try
        {
            float InSun(MaterialHandle material, bool card)
            {
                var onWall = wall.Draws[0] with { Material = material };
                return TestPixels.BrightnessAround(TestWall.ShadeInSun(gpu, card ? [onWall, wall.Card()] : [onWall], 0f), Size, Middle);
            }

            float lit = InSun(shaded, card: false);
            float inShadow = InSun(shaded, card: true);
            Assert.True(lit - inShadow > 20f, $"The card should shadow the wall's middle: {inShadow:F0} against {lit:F0} lit.");
            Assert.Equal(lit, InSun(open, card: true), 2f);

            float halfShadow = InSun(between, card: true);
            Assert.True(halfShadow - inShadow > 10f && lit - halfShadow > 10f,
                $"Half the shadow should fall between: {halfShadow:F0}, with {inShadow:F0} in shadow and {lit:F0} lit.");
            Assert.Equal(errors, gpu.ValidationErrors);
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMaterial(shaded);
            gpu.Renderer.Assets.DestroyMaterial(open);
            gpu.Renderer.Assets.DestroyMaterial(between);
        }
    }

    // Half the sun is dimmer than all of it and brighter than none, and none of it is the wall with no sun. Gives how
    // bright the wall is unlit.
    private float AssertTakesItsShareOfTheSun(TestWall wall, MaterialHandle all, MaterialHandle half, MaterialHandle none)
    {
        float whole = Brightness(Shade(wall, all, Sun, []));
        float halved = Brightness(Shade(wall, half, Sun, []));
        float dark = Brightness(Shade(wall, all, [], []));
        Assert.True(whole - halved > 20f, $"Half the sun should be dimmer than all of it: {halved:F0} against {whole:F0}.");
        Assert.True(halved - dark > 20f, $"Half the sun should still light the wall: {halved:F0} against {dark:F0} unlit.");
        TestPixels.AssertNear(Middle3(Shade(wall, all, [], [])), Middle3(Shade(wall, none, Sun, [])), 2f, "a wall that takes none of the sun, against one with no sun");
        return dark;
    }

    private static Material Wall(SurfaceShaderHandle shader) =>
        new() { BaseColor = new Vector4(0.5f, 0.5f, 0.5f, 1f), Roughness = 1f, Custom = new CustomSurface { Shader = shader } };

    private static float Brightness(byte[] pixels) => TestPixels.BrightnessAround(pixels, Size, Middle);

    private static Vector3 Middle3(byte[] pixels) => TestPixels.Around(pixels, Size, Middle, 0.5f);

    private byte[] Shade(TestWall wall, MaterialHandle material, DirectionalLight[] suns, LocalLight[] lamps, LightResponse response = default) =>
        TestWall.Shade(gpu, [wall.Draws[0] with { Material = material }], lamps, view =>
        {
            view.Lights = suns;
            view.Picture.LightResponse = response;
            return view;
        });

    private byte[] UnderSky(TestWall wall, MaterialHandle material) =>
        TestWall.Shade(gpu, [wall.Draws[0] with { Material = material }], [], view =>
        {
            view.Environment.Intensity = 1f;
            gpu.SettleSky(view);
            return view;
        });

    private SurfaceShaderHandle Shader(string folder, string line) => gpu.Renderer.Assets.CreateSurfaceShader(
        File.ReadAllBytes(TestShaders.Compile(Path.Combine(_root, folder), "daylight.frag", TestShaders.SurfaceText(line))), "daylight.frag");
}
