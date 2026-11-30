using System.Numerics;

namespace Rendition.Gpu.Tests;

// A shader saved while the game runs has to show in the next frame, with nothing else rebuilt. The test compiles a
// copy of finish.frag that paints every pixel magenta, puts it where the renderer reads compiled shaders, and puts
// the real one back afterwards.
[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class ShaderReloadGpuTests(GpuFixture shared) : IDisposable
{
    private const string LastLine = "outColor = vec4(display * display, 1.0);";
    private const string SurfaceName = "reload_test_surface.frag";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rendition-shader-reload-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void A_shader_compiled_again_shows_in_the_next_frame_and_so_does_the_old_one_put_back()
    {
        string magenta = CompileMagentaFinish();
        string compiled = Path.Combine(ShaderWatch.DefaultFolder, "finish.frag.spv");
        byte[] original = File.ReadAllBytes(compiled);

        using var gpu = new GpuFixture(disableRayTracing: false, liveShaders: true);
        var before = Middle(gpu);
        Assert.False(before is { R: > 200, G: < 50, B: > 200 }, $"The frame reads {before} before any reload, which is already magenta.");

        try
        {
            File.Copy(magenta, compiled, overwrite: true);

            // One pipeline draws with finish.frag, and nothing else is built again.
            Assert.Equal(1, gpu.Renderer.Assets.ReloadShaders(new HashSet<string> { "finish.frag" }));
            Assert.Equal((255, 0, 255), Middle(gpu));
        }
        finally
        {
            File.WriteAllBytes(compiled, original);
        }

        Assert.Equal(1, gpu.Renderer.Assets.ReloadShaders(new HashSet<string> { "finish.frag" }));
        var after = Middle(gpu);
        int furthest = Math.Max(Math.Abs(after.R - before.R), Math.Max(Math.Abs(after.G - before.G), Math.Abs(after.B - before.B)));
        Assert.True(furthest <= 8, $"The frame reads {after} with the real shader back, not the {before} it started as.");

        Assert.Equal(0, gpu.Renderer.Assets.ReloadShaders(new HashSet<string> { "no_such_shader.frag" }));
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void A_named_surface_shader_is_read_again_from_its_file()
    {
        string plain = CompileSurface("plain", "0.0");
        string glowing = CompileSurface("glowing", "50.0");
        string compiled = Path.Combine(ShaderWatch.DefaultFolder, SurfaceName + ".spv");
        File.Copy(plain, compiled, overwrite: true);

        try
        {
            using var gpu = new GpuFixture(disableRayTracing: false, liveShaders: true);
            var shader = gpu.Renderer.Assets.CreateSurfaceShader(File.ReadAllBytes(compiled), SurfaceName);
            var material = gpu.Renderer.Assets.CreateMaterial(new Material
            {
                BaseColor = new Vector4(0.5f, 0.5f, 0.5f, 1f),
                Roughness = 0.8f,
                Custom = new CustomSurface { Shader = shader },
            });
            var (vertices, indices) = TestMeshes.Quad();
            var quad = new DrawItem
            {
                Mesh = gpu.Renderer.Assets.CreateMesh(vertices, indices),
                IndexCount = (uint)indices.Length,
                Material = material,
                Transform = Matrix4x4.Identity,
            };
            var before = Middle(gpu, quad);

            File.Copy(glowing, compiled, overwrite: true);
            int built = gpu.Renderer.Assets.ReloadShaders(new HashSet<string> { SurfaceName });

            var after = Middle(gpu, quad);
            Assert.True(built > 0, "No pipeline was built again for the surface shader.");
            Assert.True(after.G > before.G + 100, $"The quad reads {after} after the glowing shader was put in, and read {before} before.");
            Assert.Equal(0, gpu.ValidationErrors);
        }
        finally
        {
            File.Delete(compiled);
        }
    }

    [Fact]
    public void A_renderer_made_without_live_shaders_builds_nothing_again()
    {
        Assert.Equal(0, shared.Renderer.Assets.ReloadShaders(new HashSet<string> { "finish.frag" }));
    }

    [Fact]
    public void Every_srgb_level_from_an_emissive_surface_reaches_the_capture_unchanged()
    {
        string compiled = Compile("exact", "exact_colour.frag", """
            #version 460
            #extension GL_GOOGLE_include_directive : require
            #include "surface.glsl"

            void main() {
                Surface surface = materialSurface();
                ivec2 cell = ivec2(gl_FragCoord.xy) & ivec2(15);
                float srgb = float(cell.x + 16 * cell.y) / 255.0;
                float linear = srgb <= 0.04045 ? srgb / 12.92 : pow((srgb + 0.055) / 1.055, 2.4);
                surface.emissive = vec3(linear);
                writeSurface(surface);
            }
            """);
        using var gpu = new GpuFixture(disableRayTracing: true);
        var assets = gpu.Renderer.Assets;
        var shader = assets.CreateSurfaceShader(File.ReadAllBytes(compiled), "exact_colour.frag");
        var material = assets.CreateMaterial(new Material
        {
            BaseColor = new Vector4(0f, 0f, 0f, 1f),
            Roughness = 1f,
            Custom = new CustomSurface { Shader = shader },
        });
        var (vertices, indices) = TestMeshes.Quad();
        var quad = new DrawItem
        {
            Mesh = assets.CreateMesh(vertices, indices),
            IndexCount = (uint)indices.Length,
            Material = material,
            Transform = Matrix4x4.CreateScale(2f),
        };
        var view = gpu.View(DebugView.None);
        view.Lights = [];
        view.Off = RenderEffects.All & ~(RenderEffects.Emissive | RenderEffects.Materials);
        view.Picture = new PictureSettings { Post = new PostSettings { Tonemapper = Tonemapper.None } };

        var pixels = gpu.Renderer.Capture(view, [quad], out int width, out int height);
        int x0 = width / 32 * 16;
        int y0 = height / 32 * 16;
        for (int value = 0; value < 256; value++)
        {
            int pixel = ((y0 + value / 16) * width + x0 + value % 16) * 4;
            Assert.Equal((value, value, value), ((int)pixels[pixel], pixels[pixel + 1], pixels[pixel + 2]));
        }

        Assert.Equal(0, gpu.Renderer.FrameParts.FrameStages.PostStage.Grade.Bakes);
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void A_custom_transparent_shader_blends_its_colour_and_reads_material_inputs()
    {
        const string name = "preview.transparent.frag";
        var path = Compile("preview", name, """
            #version 460
            #extension GL_GOOGLE_include_directive : require
            #include "transparent_surface.glsl"

            void main() {
                vec4 tint = shaderParameter(0) * shaderTexture(0, inUv);
                float opacity = tint.a * min(transparentSceneGap(), 1.0);
                writeTransparent(tint.rgb, opacity, true);
            }
            """);
        using var gpu = new GpuFixture(disableRayTracing: true);
        var assets = gpu.Renderer.Assets;
        var shader = assets.CreateSurfaceShader(File.ReadAllBytes(path), name);
        var surface = new Material { Flags = MaterialFlags.Transparent };
        surface.Custom.Shader = shader;
        surface.Custom.Parameters[0] = new Vector4(0.7f, 0.5f, 0f, 0.5f);
        surface.Custom.Textures[0] = assets.CreateTexture(TextureData.FromPixels(1, 1, TextureKind.Linear, [255, 0, 255, 255]));
        var material = assets.CreateMaterial(surface);
        var (vertices, indices) = TestMeshes.Quad();
        var quad = assets.CreateDrawItem(vertices, indices, material);
        var view = gpu.View(DebugView.None);
        view.Off = RenderEffects.All;
        var capture = TestSky.Capture(gpu, view, [quad], 2, out int width);
        var half = TestPixels.Around(capture, width, 0.5f, 0.5f);

        surface.Custom.Parameters[0].W = 1f;
        assets.UpdateMaterial(material, surface);
        capture = TestSky.Capture(gpu, view, [quad], 2, out width);
        var full = TestPixels.Around(capture, width, 0.5f, 0.5f);

        Assert.True(half.X > half.Y + 50f);
        Assert.True(full.X > half.X + 15f);
        Assert.Equal(0, gpu.ValidationErrors);
    }

    private static (int R, int G, int B) Middle(GpuFixture gpu, params DrawItem[] draws)
    {
        byte[] pixels = gpu.Renderer.Capture(gpu.View(DebugView.None), draws, out int width, out int height);
        int at = (height / 2 * width + width / 2) * 4;
        return (pixels[at], pixels[at + 1], pixels[at + 2]);
    }

    /// <summary>Compiles finish.frag with its last line painting magenta and returns the compiled file.</summary>
    private string CompileMagentaFinish()
    {
        string text = File.ReadAllText(Path.Combine(RealSources()[3], "finish.frag"));
        Assert.Contains(LastLine, text);
        return Compile("magenta", "finish.frag", text.Replace(LastLine, "outColor = vec4(1.0, 0.0, 1.0, 1.0);"));
    }

    /// <summary>Compiles a surface shader that draws the material with this much green light added to it.</summary>
    private string CompileSurface(string folder, string glow)
    {
        return Compile(
            folder,
            SurfaceName,
            "#version 460\n#extension GL_GOOGLE_include_directive : require\n#include \"surface.glsl\"\n"
            + "void main() {\n    Surface surface = materialSurface();\n"
            + $"    surface.emissive += vec3(0.0, {glow}, 0.0);\n    writeSurface(surface);\n}}\n");
    }

    /// <summary>Compiles a shader in a folder of its own the way a saved one is, and returns the compiled file.</summary>
    private string Compile(string folder, string name, string text)
    {
        string[] real = RealSources();
        string sources = Path.Combine(_root, folder, "src");
        string output = Path.Combine(_root, folder, "out");
        Directory.CreateDirectory(sources);
        Directory.CreateDirectory(output);
        string source = Path.Combine(sources, name);
        File.WriteAllText(source, text);
        File.WriteAllLines(Path.Combine(output, "Test.sources"), [real[0], real[1], real[2], sources]);

        var log = new List<string>();
        using var watch = ShaderWatch.Open(output, log.Add)!;
        watch.Compile([source]);
        Assert.True(watch.TakeChanged().Contains(name), string.Join(Environment.NewLine, log));
        return Path.Combine(output, name + ".spv");
    }

    // Where this build's shaders came from and how they were compiled.
    private static string[] RealSources() => File.ReadAllLines(Path.Combine(ShaderWatch.DefaultFolder, "Rendition.sources"));
}
