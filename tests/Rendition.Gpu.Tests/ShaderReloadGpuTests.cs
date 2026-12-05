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

    [Theory]
    [InlineData("channels.frag")]
    [InlineData("channels.transparent.frag")]
    public void A_surface_shader_that_includes_channels_reads_each_vertex_s_own(string name)
    {
        bool glass = name.EndsWith(".transparent.frag", StringComparison.Ordinal);
        string write = glass
            ? "writeTransparent(inChannel2.rgb, 1.0, true);"
            : "Surface surface = materialSurface(); surface.emissive = inChannel2.rgb; writeSurface(surface);";
        string compiled = Compile(glass ? "channels-glass" : "channels", name, $$"""
            #version 460
            #extension GL_GOOGLE_include_directive : require
            #include "{{(glass ? "transparent_surface.glsl" : "surface.glsl")}}"
            #include "channels.glsl"

            void main() {
                {{write}}
            }
            """);
        using var gpu = new GpuFixture(disableRayTracing: true);
        var assets = gpu.Renderer.Assets;
        var shader = assets.CreateSurfaceShader(File.ReadAllBytes(compiled), name);
        Assert.True(shader.ReadsChannels);
        var material = assets.CreateMaterial(new Material
        {
            BaseColor = new Vector4(0f, 0f, 0f, 1f),
            Roughness = 1f,
            Custom = new CustomSurface { Shader = shader },
            Flags = glass ? MaterialFlags.Transparent : default,
        });
        var (vertices, indices) = TestMeshes.Quad();

        // The shader shows the third channel, red on every corner, and the others are green, so a channel read from the
        // wrong place shows green.
        var channels = new Vector4[vertices.Length * 4];
        Array.Fill(channels, new Vector4(0f, 0.8f, 0f, 0f));
        for (int i = 0; i < vertices.Length; i++)
        {
            channels[i * 4 + 2] = new Vector4(0.8f, 0f, 0f, 0f);
        }

        var draw = assets.CreateDrawItem(vertices, indices, material, channels: channels);
        // A mesh with no channels in the standard shader, drawn beside it in the same frame.
        var plain = assets.CreateDrawItem(vertices, indices, assets.CreateMaterial(new Material { BaseColor = Vector4.One }));
        plain.Transform = Matrix4x4.CreateTranslation(0f, 0f, -2f);
        var view = gpu.View(DebugView.None);
        view.Lights = [];
        view.Off = RenderEffects.All & ~(RenderEffects.Materials | RenderEffects.Emissive);

        var pixels = TestSky.Capture(gpu, view, [plain, draw], 2, out int width);
        var middle = TestPixels.Around(pixels, width, 0.5f, 0.5f);
        Assert.True(middle.X > middle.Y + 100f && middle.X > middle.Z + 100f, $"The quad reads {middle}, not red.");
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void A_surface_shader_without_channels_does_not_read_them()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var shader = gpu.Renderer.Assets.CreateSurfaceShader(File.ReadAllBytes(CompileSurface("no-channels", "0.0")), SurfaceName);
        Assert.False(shader.ReadsChannels);
    }

    [Fact]
    public void Shared_surface_inputs_change_between_frames_and_return_to_their_defaults()
    {
        string compiled = Compile("frame-inputs", "frame_inputs.frag", """
            #version 460
            #extension GL_GOOGLE_include_directive : require
            #include "surface.glsl"

            void main() {
                Surface surface = materialSurface();
                surface.emissive = shaderFrameValue(7).rgb + 0.3 * shaderFrameTexture(2, vec2(0.5)).rgb;
                writeSurface(surface);
            }
            """);
        using var gpu = new GpuFixture(disableRayTracing: true);
        var assets = gpu.Renderer.Assets;
        var shader = assets.CreateSurfaceShader(File.ReadAllBytes(compiled), "frame_inputs.frag");
        var material = assets.CreateMaterial(new Material
        {
            BaseColor = new Vector4(0f, 0f, 0f, 1f),
            Roughness = 1f,
            Custom = new CustomSurface { Shader = shader },
        });
        var (vertices, indices) = TestMeshes.Quad();
        var draw = assets.CreateDrawItem(vertices, indices, material);
        var blue = assets.CreateTexture(TextureData.FromPixels(1, 1, TextureKind.Linear, [0, 0, 255, 255]));
        var view = gpu.View(DebugView.None);
        view.Lights = [];
        view.Off = RenderEffects.All & ~(RenderEffects.Materials | RenderEffects.Emissive);
        var values = new Vector4[FrameShaderInputs.MaxValues];
        values[7] = new Vector4(0.45f, 0f, 0f, 0f);
        TextureHandle?[] textures = [null, null, blue];
        view.Extras.ShaderInputs = new FrameShaderInputs(values, textures);

        var pixels = TestSky.Capture(gpu, view, [draw], 3, out int width);
        var powered = TestPixels.Around(pixels, width, 0.5f, 0.5f);
        Assert.True(powered.X > powered.Y + 50f && powered.Z > powered.Y + 50f);

        assets.WriteTextureRows(blue, 0, 1, [0, 255, 0, 255]);
        pixels = TestSky.Capture(gpu, view, [draw], 2, out width);
        var updated = TestPixels.Around(pixels, width, 0.5f, 0.5f);
        Assert.True(updated.Y > updated.Z + 50f);

        view.Extras.ShaderInputs = default;
        pixels = TestSky.Capture(gpu, view, [draw], 3, out width);
        var reset = TestPixels.Around(pixels, width, 0.5f, 0.5f);
        Assert.InRange(MathF.Abs(reset.X - reset.Y), 0f, 2f);
        Assert.InRange(MathF.Abs(reset.Z - reset.Y), 0f, 2f);
        Assert.True(reset.Y > powered.Y + 50f);
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void Two_game_dispatches_write_in_order_before_the_surface_samples_the_output()
    {
        const string kernel = "ordered_frame_compute_test.comp";
        string compiled = Compile("compute", kernel, """
            #version 460
            #extension GL_GOOGLE_include_directive : require
            #include "game_compute.glsl"
            layout(local_size_x = 1, local_size_y = 1) in;

            void main() {
                ivec2 cell = ivec2(gl_GlobalInvocationID.xy);
                vec3 old = imageLoad(outputImage, cell).rgb * computeParameters.value.a;
                imageStore(outputImage, cell, vec4(old + computeParameters.value.rgb, 1.0));
            }
            """);
        string shaderPath = Path.Combine(ShaderWatch.DefaultFolder, kernel + ".spv");
        string layoutPath = Path.Combine(ShaderWatch.DefaultFolder, kernel + ".layout.spv");
        File.Copy(compiled, shaderPath);
        File.Copy(compiled, layoutPath);
        try
        {
            CaptureDispatchedColour(kernel);
        }
        finally
        {
            File.Delete(shaderPath);
            File.Delete(layoutPath);
        }
    }

    private void CaptureDispatchedColour(string kernel)
    {
        const string name = "sample_compute_test.frag";
        string compiled = Compile("surface", name, """
            #version 460
            #extension GL_GOOGLE_include_directive : require
            #include "surface.glsl"

            void main() {
                Surface surface = materialSurface();
                surface.emissive = shaderFrameTexture(0, inUv).rgb;
                writeSurface(surface);
            }
            """);
        using var gpu = new GpuFixture(disableRayTracing: true);
        var assets = gpu.Renderer.Assets;
        var shader = assets.CreateSurfaceShader(File.ReadAllBytes(compiled), name);
        var material = assets.CreateMaterial(new Material
        {
            BaseColor = new Vector4(0f, 0f, 0f, 1f),
            Roughness = 1f,
            Custom = new CustomSurface { Shader = shader },
        });
        var (vertices, indices) = TestMeshes.Quad();
        var draw = assets.CreateDrawItem(vertices, indices, material);
        var target = assets.CreateComputeTexture(new TextureData { Width = 4, Height = 4, Kind = TextureKind.Linear, Mips = [new byte[64]] });
        TextureHandle?[] textures = [target];
        FrameComputeDispatch[] commands =
        [
            new(kernel, target, new ComputeGroups(4, 4), new Vector4(0.5f, 0f, 0f, 0f)),
            new(kernel, target, new ComputeGroups(4, 4), new Vector4(0f, 0.5f, 0f, 1f)),
        ];
        var view = gpu.View(DebugView.None);
        view.Off = RenderEffects.All & ~(RenderEffects.Materials | RenderEffects.Emissive);
        view.Extras.ShaderInputs = new FrameShaderInputs([], textures, commands);

        var bytes = gpu.Renderer.Capture(view, [draw], out int width, out int height);
        var color = TestPixels.Mean(bytes, width, width / 2, height / 2, 2);

        Assert.True(color.X > color.Z + 90f && color.Y > color.Z + 90f);
        Assert.InRange(MathF.Abs(color.X - color.Y), 0f, 3f);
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

    [Fact]
    public void A_custom_transparent_shader_sees_an_offscreen_panel_only_when_it_is_a_reflection_source()
    {
        const string name = "planar.transparent.frag";
        var path = Compile("planar", name, """
            #version 460
            #extension GL_GOOGLE_include_directive : require
            #include "transparent_surface.glsl"

            void main() {
                vec4 reflection = transparentPlanarReflection(transparentPlanarUv(inPosition));
                writeTransparent(reflection.rgb * reflection.a, 1.0, true);
            }
            """);
        using var gpu = new GpuFixture(disableRayTracing: true);
        var assets = gpu.Renderer.Assets;
        var water = new Material { Flags = MaterialFlags.Transparent | MaterialFlags.NoSceneColorCopy };
        water.Custom.Shader = assets.CreateSurfaceShader(File.ReadAllBytes(path), name);
        var panel = new Material
        {
            BaseColor = new Vector4(0f, 0f, 0f, 1f),
            Emissive = new Vector3(6f, 0.2f, 0.2f),
            Flags = MaterialFlags.ReflectionSource,
        };
        var panelMaterial = assets.CreateMaterial(panel);
        var quad = TestMeshes.Quad();
        var floor = assets.CreateDrawItem(quad.Vertices, quad.Indices, assets.CreateMaterial(water))
            with { Transform = Matrix4x4.CreateRotationX(-MathF.PI / 2f) * Matrix4x4.CreateScale(20f) };
        var glowing = assets.CreateDrawItem(quad.Vertices, quad.Indices, panelMaterial)
            with { Transform = Matrix4x4.CreateScale(3f, 1.5f, 1f) * Matrix4x4.CreateTranslation(0f, 2.2f, -4f) };

        var view = gpu.View(DebugView.None);
        view.CameraPosition = new Vector3(0f, 1.5f, 2f);
        view.View = Matrix4x4.CreateLookAt(view.CameraPosition, new Vector3(0f, 0f, -1f), Vector3.UnitY);
        view.Projection = Projection.OrthographicReversedZ(4f, 1f, 0.1f, 30f);
        view.Off = RenderEffects.All & ~(RenderEffects.PlanarReflections | RenderEffects.Emissive | RenderEffects.Materials);
        view.Lights = [];
        view.Extras.ReflectionPlane = new ReflectionPlane(0f) { SourceCaptureHeight = 96, RefreshInterval = 2 };
        var marked = TestSky.Capture(gpu, view, [floor, glowing], 2, out int width);
        var reflected = TestPixels.Around(marked, width, 0.5f, 0.66f);
        var top = TestPixels.Around(marked, width, 0.5f, 0.05f);

        panel.Flags = MaterialFlags.None;
        assets.UpdateMaterial(panelMaterial, panel);
        var unmarked = TestSky.Capture(gpu, view, [floor, glowing], 2, out width);
        var empty = TestPixels.Around(unmarked, width, 0.5f, 0.66f);

        Assert.True(reflected.X > reflected.Y + 60f);
        Assert.True(top.X < top.Y + 10f);
        Assert.True(empty.X < empty.Y + 10f);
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
        string flags = name.EndsWith(".comp", StringComparison.Ordinal) ? real[1] + " -O0" : real[1];
        File.WriteAllLines(Path.Combine(output, "Test.sources"), [real[0], flags, real[2], sources]);

        var log = new List<string>();
        using var watch = ShaderWatch.Open(output, log.Add)!;
        watch.Compile([source]);
        Assert.True(watch.TakeChanged().Contains(name), string.Join(Environment.NewLine, log));
        return Path.Combine(output, name + ".spv");
    }

    // Where this build's shaders came from and how they were compiled.
    private static string[] RealSources() => File.ReadAllLines(Path.Combine(ShaderWatch.DefaultFolder, "Rendition.sources"));
}
