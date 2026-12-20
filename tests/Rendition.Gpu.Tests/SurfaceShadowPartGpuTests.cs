using System.Numerics;

namespace Rendition.Gpu.Tests;

// A surface shader's shadow part, the shader built with SURFACE_SHADOW, runs in the shadow maps, so the pixels the
// shader discards cast no shadow. The one here discards every pixel when the material's first parameter is over a half.
[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class SurfaceShadowPartGpuTests(GpuFixture gpu) : IDisposable
{
    private const string Lines = "if (shaderParameter(0).x > 0.5) { discard; }";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rendition-shadow-part-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void A_shadow_part_s_discard_leaves_no_shadow()
    {
        int errors = gpu.ValidationErrors;
        var (code, shadow) = TestShaders.CompileShadowed(_root, "cut.frag", TestShaders.SurfaceText(Lines));
        var shader = gpu.Renderer.Assets.CreateSurfaceShader(File.ReadAllBytes(code), "cut.frag", shadow: File.ReadAllBytes(shadow));

        var (whole, cut) = ShadeBeforeAndAfterCutting(shader);

        Assert.True(shader.CutsShadows);
        Assert.True(cut - whole > 10f, $"The shadow should go when every pixel is discarded: {cut} after, {whole} before.");
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_shader_without_a_shadow_part_casts_its_whole_mesh_s_shadow()
    {
        string code = TestShaders.Compile(_root, "whole.frag", TestShaders.SurfaceText(Lines));
        var shader = gpu.Renderer.Assets.CreateSurfaceShader(File.ReadAllBytes(code), "whole.frag");

        var (whole, cut) = ShadeBeforeAndAfterCutting(shader);

        Assert.False(shader.CutsShadows);
        Assert.True(MathF.Abs(cut - whole) < 3f, $"The shadow should stay as it was: {cut} after, {whole} before.");
    }

    [Fact]
    public void A_shader_with_a_vertex_part_can_t_have_a_shadow_part()
    {
        var (fragment, part) = SurfaceVertexGpuTests.Compile(Path.Combine(_root, "moving"), withChannels: false, "vec3(0.0)");
        var (_, shadow) = TestShaders.CompileShadowed(Path.Combine(_root, "cut"), "cut.frag", TestShaders.SurfaceText(Lines));

        var error = Assert.Throws<ArgumentException>(
            () => gpu.Renderer.Assets.CreateSurfaceShader(fragment, null, part, shadow: File.ReadAllBytes(shadow)));

        Assert.StartsWith("A surface shader with a vertex part can't have a shadow part.", error.Message);
    }

    // How bright the wall is where the cube's shadow falls, with the cube whole and then with every pixel discarded.
    private (float Whole, float Cut) ShadeBeforeAndAfterCutting(SurfaceShaderHandle shader)
    {
        var (spots, draws) = SurfaceVertexGpuTests.ShadowScene(gpu, shader, out var set);

        float Shade()
        {
            var pixels = TestSky.Capture(gpu, SurfaceVertexGpuTests.Lit(gpu, spots), draws, 3, out int width);
            return TestPixels.Brightness(TestPixels.Around(pixels, width, 0.36f, 0.58f));
        }

        float whole = Shade();
        set(new Vector3(1f, 0f, 0f));
        return (whole, Shade());
    }
}
