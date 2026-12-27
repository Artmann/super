using System.Numerics;

namespace Rendition.Gpu.Tests;

// A transparent surface shader gets a copy of the scene behind it only when its code reads one. Both shaders here show
// draw.tint.w, which is 1 when a copy was made for the draw, as green.
[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class SceneCopyGpuTests
{
    private const string Name = "scene_copy_test.transparent.frag";

    [Fact]
    public void Only_a_shader_that_reads_the_scene_gets_a_copy_until_it_is_built_again()
    {
        using var installed = new InstalledShaders();
        installed.Install(Name, Text("vec3(0.0)"));
        using var gpu = new GpuFixture(disableRayTracing: true, liveShaders: true);

        Assert.True(Green(gpu) < 20f, "A copy was made for a shader that never reads it.");

        // The same handle and material draw with the new code.
        installed.Install(Name, Text("transparentSceneColor(vec2(0.5)).rgb * 0.001"));
        Assert.True(gpu.Renderer.Assets.ReloadShaders(new HashSet<string> { Name }) > 0);
        Assert.True(Green(gpu) > 100f, "No copy was made for a shader that reads it since it was built again.");
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void A_shader_that_reads_the_scene_from_the_start_gets_a_copy()
    {
        using var installed = new InstalledShaders();
        installed.Install(Name, Text("transparentSceneColor(vec2(0.5)).rgb * 0.001"));
        using var gpu = new GpuFixture(disableRayTracing: true);

        Assert.True(Green(gpu) > 100f, "No copy was made for a shader that reads it.");
        Assert.Equal(0, gpu.ValidationErrors);
    }

    private DrawItem? _quad;

    private float Green(GpuFixture gpu)
    {
        if (_quad is null)
        {
            var assets = gpu.Renderer.Assets;
            var surface = new Material { Flags = MaterialFlags.Transparent };
            surface.Custom.Shader = assets.CreateSurfaceShader(File.ReadAllBytes(Path.Combine(ShaderWatch.DefaultFolder, Name + ".spv")), Name);
            var (vertices, indices) = TestMeshes.Quad();
            _quad = assets.CreateDrawItem(vertices, indices, assets.CreateMaterial(surface));
        }

        var view = gpu.View(DebugView.None);
        view.Off = RenderEffects.All;
        return TestPixels.Around(TestSky.Capture(gpu, view, [_quad.Value], 2, out int width), width, 0.5f, 0.5f).Y;
    }

    private static string Text(string behind) => $$"""
        #version 460
        #extension GL_GOOGLE_include_directive : require
        #include "transparent_surface.glsl"

        void main() {
            writeTransparent({{behind}} + vec3(0.0, draw.tint.w, 0.0), 1.0, true);
        }
        """;
}
