using System.Numerics;

namespace Rendition.Gpu.Tests;

// A surface shader can ask to be lit somewhere other than where it is. A light sits 0.2 metres in front of the middle
// of a wall, which is much brighter there than 1.2 metres to the side.
[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class LitPositionGpuTests(GpuFixture gpu) : IDisposable
{
    private const int Size = 256;
    private const float Middle = 0.5f;
    private const float Aside = 0.86f;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rendition-lit-position-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void A_surface_lit_at_one_place_is_lit_the_same_all_over()
    {
        int errors = gpu.ValidationErrors;
        using var wall = TestWall.Facing(gpu);
        var where = gpu.Renderer.Assets.CreateSurfaceShader(File.ReadAllBytes(Compile("where-it-is", "")), "lit.frag");
        var middle = gpu.Renderer.Assets.CreateSurfaceShader(
            File.ReadAllBytes(Compile("at-the-middle", "lightSurfaceAt(vec3(0.0, 0.0, inPosition.z));")), "lit.frag");
        var plain = gpu.Renderer.Assets.CreateMaterial(Wall(where));
        var moved = gpu.Renderer.Assets.CreateMaterial(Wall(middle));
        try
        {
            var asItIs = Shade(wall, plain);
            var atTheMiddle = Shade(wall, moved);

            Assert.True(Brightness(asItIs, Middle) - Brightness(asItIs, Aside) > 10f,
                $"Lit where it is, the wall should be dimmer to the side: {Brightness(asItIs, Aside):F0} against {Brightness(asItIs, Middle):F0}.");
            Assert.True(Brightness(atTheMiddle, Aside) - Brightness(asItIs, Aside) > 10f,
                $"Lit at its middle, the wall's side should be brighter: {Brightness(atTheMiddle, Aside):F0} against {Brightness(asItIs, Aside):F0}.");
            TestPixels.AssertNear(
                TestPixels.Around(atTheMiddle, Size, Middle, 0.5f), TestPixels.Around(atTheMiddle, Size, Aside, 0.5f), 2f,
                "the side of a wall lit at its middle");
            Assert.Equal(errors, gpu.ValidationErrors);
        }
        finally
        {
            gpu.Renderer.Assets.DestroyMaterial(plain);
            gpu.Renderer.Assets.DestroyMaterial(moved);
        }
    }

    private static Material Wall(SurfaceShaderHandle shader) =>
        new() { BaseColor = new Vector4(0.5f, 0.5f, 0.5f, 1f), Roughness = 1f, Custom = new CustomSurface { Shader = shader } };

    private static float Brightness(byte[] pixels, float across) => TestPixels.BrightnessAround(pixels, Size, across);

    // The frame's pixels: the wall drawn with the material, lit by the one light.
    private byte[] Shade(TestWall wall, MaterialHandle material) =>
        TestWall.Shade(gpu, [wall.Draws[0] with { Material = material }], [LightFalloffGpuTests.Light()]);

    // Compiles a surface shader that draws the material, after running a line of its own.
    private string Compile(string folder, string line) =>
        TestShaders.Compile(Path.Combine(_root, folder), "lit.frag", TestShaders.SurfaceText(line));
}
