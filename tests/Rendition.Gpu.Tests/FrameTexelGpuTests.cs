using System.Numerics;

namespace Rendition.Gpu.Tests;

// A frame texture's texels can hold packed values, where any blending with a neighbour gives nonsense. The shader here
// shows one texel a pixel, and the neighbours are as unlike as bytes can be.
[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class FrameTexelGpuTests(GpuFixture gpu) : IDisposable
{
    private const int Across = 4;
    private const int Down = 2;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rendition-frame-texel-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void A_surface_shader_reads_each_texel_of_a_frame_texture_as_it_was_written()
    {
        (int R, int G, int B)[] texels =
        [
            (0, 255, 17), (255, 0, 200), (3, 254, 0), (128, 1, 255),
            (255, 255, 0), (0, 2, 254), (201, 0, 99), (0, 255, 255),
        ];
        var texture = gpu.Renderer.Assets.CreateTexture(TextureData.FromPixels(
            Across, Down, TextureKind.Linear, [.. texels.SelectMany(t => new[] { (byte)t.R, (byte)t.G, (byte)t.B, (byte)255 })]));

        // In slot 2, so a shader that read the first slot would show white.
        var shown = Show("shaderFrameTexel(2, ivec2(gl_FragCoord.xy) & ivec2(3, 1))", [null, null, texture]);

        Assert.Equal(texels, shown);
    }

    [Theory]
    [InlineData("shaderFrameTexel(slot, ivec2(0))")]
    [InlineData("shaderFrameTexture(slot, vec2(0.5))")]
    public void A_surface_shader_reads_all_eight_frame_textures_each_from_its_own_slot(string read)
    {
        (int R, int G, int B)[] colours =
        [
            (255, 0, 0), (0, 255, 0), (0, 0, 255), (255, 255, 0),
            (0, 255, 255), (255, 0, 255), (128, 0, 0), (0, 128, 0),
        ];
        TextureHandle?[] slots =
        [
            .. colours.Select(c => gpu.Renderer.Assets.CreateTexture(TextureData.FromPixels(
                1, 1, TextureKind.Linear, [(byte)c.R, (byte)c.G, (byte)c.B, 255]))),
        ];

        // Each pixel of the block shows the slot of its own number.
        var shown = Show(read.Replace("slot", "(int(gl_FragCoord.x) & 3) + 4 * (int(gl_FragCoord.y) & 1)"), slots);

        Assert.Equal(colours, shown);
    }

    // The block of pixels at the middle of a quad that shows what the shader expression reads, row by row.
    private (int R, int G, int B)[] Show(string read, TextureHandle?[] slots)
    {
        int errors = gpu.ValidationErrors;
        var assets = gpu.Renderer.Assets;
        var material = assets.CreateMaterial(new Material
        {
            BaseColor = new Vector4(0f, 0f, 0f, 1f),
            Roughness = 1f,
            Custom = new CustomSurface { Shader = assets.CreateSurfaceShader(File.ReadAllBytes(CompileShader(read)), "frame_texel.frag") },
        });
        var (vertices, indices) = TestMeshes.Quad();
        var quad = assets.CreateDrawItem(vertices, indices, material) with { Transform = Matrix4x4.CreateScale(2f) };
        var view = gpu.View(DebugView.None);
        view.Lights = [];
        view.Off = RenderEffects.All & ~(RenderEffects.Emissive | RenderEffects.Materials);
        view.Picture = new PictureSettings { Post = new PostSettings { Tonemapper = Tonemapper.None } };
        view.Extras.ShaderInputs = new FrameShaderInputs([], slots);

        var pixels = gpu.Renderer.Capture(view, [quad], out int width, out int height);

        int left = width / 2 / Across * Across;
        int top = height / 2 / Down * Down;
        Assert.Equal(errors, gpu.ValidationErrors);
        return [.. Enumerable.Range(0, Across * Down).Select(i =>
        {
            int at = ((top + i / Across) * width + left + i % Across) * 4;
            return ((int)pixels[at], (int)pixels[at + 1], (int)pixels[at + 2]);
        })];
    }

    // Shows what the expression reads at each pixel, as light that comes out of the capture as the bytes it read.
    private string CompileShader(string read) => TestShaders.Compile(_root, "frame_texel.frag", $$"""
        #version 460
        #extension GL_GOOGLE_include_directive : require
        #include "surface.glsl"

        void main() {
            Surface surface = materialSurface();
            vec3 srgb = {{read}}.rgb;
            surface.emissive = mix(srgb / 12.92, pow((srgb + 0.055) / 1.055, vec3(2.4)), greaterThan(srgb, vec3(0.04045)));
            writeSurface(surface);
        }
        """);
}
