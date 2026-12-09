using System.Numerics;

namespace Rendition.Gpu.Tests;

// A surface shader can take a share of the suns' and the sky's light, and of the suns' shadows, with takeDaylight. The
// point and spot lights stay whole.
[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class SurfaceDaylightGpuTests(GpuFixture gpu) : IDisposable
{
    private const int Size = 256;
    private const float Middle = 0.5f;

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
            DirectionalLight[] sun = [new() { Direction = Vector3.UnitZ, Radiance = new Vector3(2f) }];
            LocalLight[] lamp = [LightFalloffGpuTests.Light()];

            float whole = Brightness(Shade(wall, all, sun, []));
            float halved = Brightness(Shade(wall, half, sun, []));
            float dark = Brightness(Shade(wall, all, [], []));
            Assert.True(whole - halved > 20f, $"Half the sun should be dimmer than all of it: {halved:F0} against {whole:F0}.");
            Assert.True(halved - dark > 20f, $"Half the sun should still light the wall: {halved:F0} against {dark:F0} unlit.");
            TestPixels.AssertNear(Middle3(Shade(wall, all, [], [])), Middle3(Shade(wall, none, sun, [])), 2f, "a wall that takes none of the sun, against one with no sun");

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

    private static Material Wall(SurfaceShaderHandle shader) =>
        new() { BaseColor = new Vector4(0.5f, 0.5f, 0.5f, 1f), Roughness = 1f, Custom = new CustomSurface { Shader = shader } };

    private static float Brightness(byte[] pixels) => TestPixels.BrightnessAround(pixels, Size, Middle);

    private static Vector3 Middle3(byte[] pixels) => TestPixels.Around(pixels, Size, Middle, 0.5f);

    private byte[] Shade(TestWall wall, MaterialHandle material, DirectionalLight[] suns, LocalLight[] lamps) =>
        TestWall.Shade(gpu, [wall.Draws[0] with { Material = material }], lamps, view =>
        {
            view.Lights = suns;
            return view;
        });

    private SurfaceShaderHandle Shader(string folder, string line) => gpu.Renderer.Assets.CreateSurfaceShader(
        File.ReadAllBytes(TestShaders.Compile(Path.Combine(_root, folder), "daylight.frag", TestShaders.SurfaceText(line))), "daylight.frag");
}
