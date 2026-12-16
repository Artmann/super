using System.Numerics;

namespace Rendition.Gpu.Tests;

// A surface shader can light its pixel with light it works out itself. It shows the surface's base colour, stays out
// of the frame's light limit unless the limit counts it, and fades in daylight as the frame's point and spot lights do.
[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class SurfaceOwnLightGpuTests(GpuFixture gpu) : IDisposable
{
    private const int Size = 256;
    private const float Middle = 0.5f;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rendition-own-light-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void A_surface_lit_by_its_own_light_shows_in_the_dark_and_fades_in_daylight()
    {
        int errors = gpu.ValidationErrors;
        using var wall = TestWall.Facing(gpu);
        var unlit = gpu.Renderer.Assets.CreateMaterial(Wall(Shader("unlit", "")));
        var lit = gpu.Renderer.Assets.CreateMaterial(Wall(Shader("lit", "lightSurfaceBy(vec3(0.5));")));
        var glowing = gpu.Renderer.Assets.CreateMaterial(Wall(Shader("glowing", "surface.emissive += vec3(0.25);")));
        try
        {
            DirectionalLight[] sun = [new() { Direction = Vector3.UnitZ, Radiance = new Vector3(2f) }];
            var fade = new LightResponse(default, new LocalLightFade(0f, 0.1f));

            // In the dark the light shows whether the frame fades or not, as half the wall's grey.
            var dark = Shade(wall, lit, [], fade);
            Assert.True(Brightness(dark) - Brightness(Shade(wall, unlit, [], fade)) > 30f, $"The wall's own light should show in the dark: {Brightness(dark):F0}.");
            TestPixels.AssertNear(Middle3(dark), Middle3(Shade(wall, glowing, [], fade)), 2f, "a grey wall lit by half, against one glowing a quarter");

            // In the sun it fades to nothing with a fade, and stays without one. Glow doesn't fade.
            var sunOnly = Shade(wall, unlit, sun, fade);
            TestPixels.AssertNear(Middle3(sunOnly), Middle3(Shade(wall, lit, sun, fade)), 2f, "the sunlit wall with its own light faded out");
            Assert.True(Brightness(Shade(wall, lit, sun, default)) - Brightness(sunOnly) > 10f, "Without a fade the wall's own light should show in the sun.");
            Assert.True(Brightness(Shade(wall, glowing, sun, fade)) - Brightness(sunOnly) > 10f, "A glow should show in the sun whatever the fade.");
            Assert.Equal(errors, gpu.ValidationErrors);
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMaterial(unlit);
            gpu.Renderer.Assets.DestroyMaterial(lit);
            gpu.Renderer.Assets.DestroyMaterial(glowing);
        }
    }

    [Fact]
    public void A_light_limit_that_counts_own_light_bends_it_with_the_rest()
    {
        int errors = gpu.ValidationErrors;
        using var wall = TestWall.Facing(gpu);
        var lit = gpu.Renderer.Assets.CreateMaterial(Wall(Shader("bright", "lightSurfaceBy(vec3(1.5));")));
        try
        {
            var unlimited = Shade(wall, lit, [], default);
            var limitedApart = Shade(wall, lit, [], new LightResponse(new LightLimit(0.5f), default));
            var limited = Shade(wall, lit, [], new LightResponse(new LightLimit(0.5f, OwnLight: true), default));
            var roomy = Shade(wall, lit, [], new LightResponse(new LightLimit(1000f, OwnLight: true), default));

            // A limit that doesn't count it leaves it alone, as one it doesn't reach does.
            TestPixels.AssertNear(Middle3(unlimited), Middle3(limitedApart), 2f, "the own light under a limit that leaves it out");
            TestPixels.AssertNear(Middle3(unlimited), Middle3(roomy), 2f, "the own light under a limit it doesn't reach");
            Assert.True(Brightness(unlimited) - Brightness(limited) > 30f,
                $"A limit that counts own light should dim light over it: {Brightness(limited):F0} against {Brightness(unlimited):F0}.");
            Assert.Equal(errors, gpu.ValidationErrors);
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMaterial(lit);
        }
    }

    [Fact]
    public void A_glow_in_a_colour_the_surface_lacks_does_not_count_as_that_much_own_light()
    {
        int errors = gpu.ValidationErrors;
        using var wall = TestWall.Facing(gpu);
        var lit = gpu.Renderer.Assets.CreateMaterial(Wall(Shader("mixed", "lightSurfaceBy(vec3(0.5)); surface.emissive += vec3(0.0, 0.0, 0.5);"))
            with { BaseColor = new Vector4(0.5f, 0f, 0f, 1f) });
        try
        {
            var unlimited = Shade(wall, lit, [], default);
            var limited = Shade(wall, lit, [], new LightResponse(new LightLimit(1.2f, OwnLight: true), default));

            TestPixels.AssertNear(Middle3(unlimited), Middle3(limited), 2f, "own light under the limit, beside a blue glow on red");
            Assert.Equal(errors, gpu.ValidationErrors);
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMaterial(lit);
        }
    }

    [Fact]
    public void Puddle_water_seen_at_a_low_angle_counts_its_own_light_no_higher()
    {
        int errors = gpu.ValidationErrors;
        var (vertices, indices) = TestMeshes.Quad();
        var floor = gpu.Renderer.Assets.CreateMaterial(Wall(Shader("puddle", "lightSurfaceBy(vec3(0.5));")) with { Flags = MaterialFlags.Puddles });
        DrawItem[] draws =
        [
            gpu.Renderer.Assets.CreateDrawItem(vertices, indices, floor) with
            {
                Transform = Matrix4x4.CreateRotationX(-MathF.PI / 2f) * Matrix4x4.CreateScale(8f) * Matrix4x4.CreateTranslation(0f, -1f, 0f),
            },
        ];
        gpu.RenderOneFrame(); // Uploads the mesh.
        try
        {
            byte[] Low(LightResponse response) => TestWall.Shade(gpu, draws, [], view =>
            {
                var eye = new Vector3(0f, -0.6f, 3f);
                view.View = Matrix4x4.CreateLookAt(eye, new Vector3(0f, -1f, 0f), Vector3.UnitY);
                view.CameraPosition = eye;
                view.Weather = new WeatherSettings { Puddles = new PuddleSettings(Level: -0.996f) }; // 4 mm of water, too shallow for silt to darken it.
                view.Picture.LightResponse = response;
                return view;
            });

            var unlimited = Low(default);
            var limited = Low(new LightResponse(new LightLimit(0.8f, Knee: 1f, OwnLight: true), default));

            TestPixels.AssertNear(Middle3(unlimited), Middle3(limited), 2f, "a puddle's own light under the limit");
            Assert.Equal(errors, gpu.ValidationErrors);
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMaterial(floor);
        }
    }

    private static Material Wall(SurfaceShaderHandle shader) =>
        new() { BaseColor = new Vector4(0.5f, 0.5f, 0.5f, 1f), Roughness = 1f, Custom = new CustomSurface { Shader = shader } };

    private static float Brightness(byte[] pixels) => TestPixels.BrightnessAround(pixels, Size, Middle);

    private static Vector3 Middle3(byte[] pixels) => TestPixels.Around(pixels, Size, Middle, 0.5f);

    private byte[] Shade(TestWall wall, MaterialHandle material, DirectionalLight[] suns, LightResponse response) =>
        TestWall.Shade(gpu, [wall.Draws[0] with { Material = material }], [], view =>
        {
            view.Lights = suns;
            view.Picture.LightResponse = response;
            return view;
        });

    private SurfaceShaderHandle Shader(string folder, string line) => gpu.Renderer.Assets.CreateSurfaceShader(
        File.ReadAllBytes(TestShaders.Compile(Path.Combine(_root, folder), "own_light.frag", TestShaders.SurfaceText(line))), "own_light.frag");
}
