using System.Numerics;
using System.Runtime.InteropServices;

namespace Rendition.Gpu.Tests;

// The frame's data is a storage buffer the surface shaders read as shaderFrameData, in the vertex part and the fragment
// part. The shaders here move each vertex by the second vec4 and show the third as their colour.
[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class SurfaceDataGpuTests(GpuFixture gpu) : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rendition-surface-data-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_surface_shader_reads_the_frame_s_data_in_its_vertex_and_fragment_parts(bool glass)
    {
        int errors = gpu.ValidationErrors;
        var assets = gpu.Renderer.Assets;
        var storage = gpu.Renderer.StorageBuffers();
        var data = storage.Create(3 * 16);
        var surface = new Material { BaseColor = new Vector4(0f, 0f, 0f, 1f), Roughness = 1f, Flags = glass ? MaterialFlags.Transparent : default };
        surface.Custom.Shader = Shader(glass);
        var material = assets.CreateMaterial(surface);
        var (vertices, indices) = TestMeshes.Quad();
        var quad = assets.CreateDrawItem(vertices, indices, material);
        byte[] Capture(Vector3 offset, Vector3 color, out int width)
        {
            Vector4[] values = [new Vector4(9f), new Vector4(offset, 0f), new Vector4(color, 0f)];
            storage.Write(data, 0, MemoryMarshal.AsBytes(values.AsSpan()));
            var view = gpu.View(DebugView.None);
            view.Lights = [];
            view.Off = RenderEffects.All & ~(RenderEffects.Materials | RenderEffects.Emissive);
            view.Extras.ShaderInputs = new FrameShaderInputs([], []) { Data = data };
            return TestSky.Capture(gpu, view, [quad], 2, out width);
        }

        var still = Capture(Vector3.Zero, new Vector3(0.8f, 0f, 0f), out int width);
        var moved = Capture(new Vector3(0.8f, 0f, 0f), new Vector3(0.8f, 0f, 0f), out width);
        var green = Capture(new Vector3(0.8f, 0f, 0f), new Vector3(0f, 0.8f, 0f), out width);

        var middleBefore = TestPixels.Around(still, width, 0.5f, 0.5f);
        var rightBefore = TestPixels.Around(still, width, 0.82f, 0.5f);
        var middleAfter = TestPixels.Around(moved, width, 0.5f, 0.5f);
        var rightAfter = TestPixels.Around(moved, width, 0.82f, 0.5f);
        var rightGreen = TestPixels.Around(green, width, 0.82f, 0.5f);
        Assert.True(middleBefore.X > middleBefore.Y + 100f, $"The quad should start in the middle, red: {middleBefore}.");
        Assert.True(rightBefore.X < rightBefore.Y + 50f, $"Nothing should be to the right at first: {rightBefore}.");
        Assert.True(rightAfter.X > rightAfter.Y + 100f, $"The data should have moved the quad right: {rightAfter}.");
        Assert.True(middleAfter.X < middleAfter.Y + 50f, $"The middle should be left empty: {middleAfter}.");
        Assert.True(rightGreen.Y > rightGreen.X + 100f, $"The data should have turned the quad green: {rightGreen}.");
        Assert.Equal(errors, gpu.ValidationErrors);
        storage.Destroy(data);
    }

    [Fact]
    public void Data_larger_than_the_surface_shaders_can_read_is_refused()
    {
        var storage = gpu.Renderer.StorageBuffers();
        var large = storage.Create(FrameShaderInputs.MaxDataBytes + 16);
        int errors = gpu.ValidationErrors;
        var refused = Assert.Throws<ArgumentException>(() => Render(large));

        // The buffer's first zeros are sent by a frame, which has to finish before the buffer goes.
        TestSky.Capture(gpu, gpu.View(DebugView.None), [], 2, out _);
        storage.Destroy(large);
        TestSky.Capture(gpu, gpu.View(DebugView.None), [], 3, out _);
        Assert.Equal(errors, gpu.ValidationErrors);
        Assert.Contains($"at most {FrameShaderInputs.MaxDataBytes} bytes, not {FrameShaderInputs.MaxDataBytes + 16}", refused.Message);
    }

    private void Render(StorageBufferHandle data)
    {
        var view = gpu.View(DebugView.None);
        view.Extras.ShaderInputs = new FrameShaderInputs([], []) { Data = data };
        gpu.Renderer.Render(view, []);
    }

    // A shader, solid or glass, whose vertex part moves by the data's second vec4 and whose colour is its third.
    private SurfaceShaderHandle Shader(bool glass)
    {
        string folder = Path.Combine(_root, Guid.NewGuid().ToString("N"));
        string name = glass ? "data.transparent" : "data";
        string fragment = TestShaders.Compile(Path.Combine(folder, "fragment"), name + ".frag", glass
            ? """
              #version 460
              #extension GL_GOOGLE_include_directive : require
              #include "transparent_surface.glsl"

              void main() {
                  writeTransparent(shaderFrameData(2).rgb, 1.0, true);
              }
              """
            : """
              #version 460
              #extension GL_GOOGLE_include_directive : require
              #include "surface.glsl"

              void main() {
                  Surface surface = materialSurface();
                  surface.emissive = shaderFrameData(2).rgb;
                  writeSurface(surface);
              }
              """);
        string vertex = TestShaders.Compile(Path.Combine(folder, "vertex"), name + ".surface.vert", """
            #version 460
            #extension GL_GOOGLE_include_directive : require
            #include "surface_vertex.glsl"

            vec3 vertexOffset(SurfaceVertex vertex) {
                return shaderFrameData(1).xyz;
            }
            """);
        string compiled = Path.GetDirectoryName(vertex)!;
        byte[] Part(string kind) => File.ReadAllBytes(Path.Combine(compiled, name + kind + ".spv"));
        var code = new SurfaceVertexCode(Part(".surface.vert"), Part(".surface.channels.vert"), Part(".surface.shadow.vert"));
        return gpu.Renderer.Assets.CreateSurfaceShader(File.ReadAllBytes(fragment), name + ".frag", code);
    }
}
