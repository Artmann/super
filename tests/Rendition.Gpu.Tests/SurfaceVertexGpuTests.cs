using System.Numerics;

namespace Rendition.Gpu.Tests;

// A surface shader's vertex part moves what's drawn with it, in the shadow maps too. The one here moves every vertex
// by the material's first parameter.
[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class SurfaceVertexGpuTests(GpuFixture gpu) : IDisposable
{
    private const string VertexPart = """
        #version 460
        #extension GL_GOOGLE_include_directive : require
        #include "surface_vertex.glsl"

        vec3 vertexOffset(SurfaceVertex vertex) {
            return shaderParameter(0).xyz;
        }
        """;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "rendition-surface-vertex-" + Guid.NewGuid().ToString("N"));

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
    public void A_vertex_part_moves_the_surface_drawn_with_it(bool withChannels)
    {
        int errors = gpu.ValidationErrors;
        var assets = gpu.Renderer.Assets;
        var shader = Shader(withChannels);
        var surface = new Material { BaseColor = new Vector4(0f, 0f, 0f, 1f), Roughness = 1f };
        surface.Custom.Shader = shader;
        var material = assets.CreateMaterial(surface);
        var (vertices, indices) = TestMeshes.Quad();
        var channels = new Vector4[vertices.Length * 4];
        Array.Fill(channels, new Vector4(0.8f, 0f, 0f, 0f));
        var quad = assets.CreateDrawItem(vertices, indices, material, channels: withChannels ? channels : null);
        var view = gpu.View(DebugView.None);
        view.Lights = [];
        view.Off = RenderEffects.All & ~(RenderEffects.Materials | RenderEffects.Emissive);

        var still = TestSky.Capture(gpu, view, [quad], 2, out int width);
        surface.Custom.Parameters[0] = new Vector4(0.8f, 0f, 0f, 0f);
        assets.UpdateMaterial(material, surface);
        var moved = TestSky.Capture(gpu, view, [quad], 2, out width);

        var middleBefore = TestPixels.Around(still, width, 0.5f, 0.5f);
        var rightBefore = TestPixels.Around(still, width, 0.82f, 0.5f);
        var middleAfter = TestPixels.Around(moved, width, 0.5f, 0.5f);
        var rightAfter = TestPixels.Around(moved, width, 0.82f, 0.5f);
        Assert.True(middleBefore.X > middleBefore.Y + 100f, $"The quad should start in the middle: {middleBefore}.");
        Assert.True(rightAfter.X > rightAfter.Y + 100f, $"The quad should have moved right: {rightAfter}.");
        Assert.True(rightBefore.X < rightBefore.Y + 50f, $"Nothing should be to the right at first: {rightBefore}.");
        Assert.True(middleAfter.X < middleAfter.Y + 50f, $"The middle should be left empty: {middleAfter}.");
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_shadow_follows_the_vertices_its_caster_s_vertex_part_moves()
    {
        int errors = gpu.ValidationErrors;
        var assets = gpu.Renderer.Assets;
        var surface = new Material { BaseColor = Vector4.One, Roughness = 1f };
        surface.Custom.Shader = Shader(withChannels: false);
        var material = assets.CreateMaterial(surface);
        var (quadVertices, quadIndices) = TestMeshes.Quad();
        var (cubeVertices, cubeIndices) = TestMeshes.Cube();
        var wall = assets.CreateDrawItem(quadVertices, quadIndices, gpu.Matte)
            with { Transform = Matrix4x4.CreateScale(4f) * Matrix4x4.CreateTranslation(0f, 0f, -1f) };
        var cube = assets.CreateDrawItem(cubeVertices, cubeIndices, material)
            with { Transform = Matrix4x4.CreateScale(0.3f) };
        var light = new Vector3(0.6f, 0.3f, 1.5f);
        LocalLight[] spots = [new LocalLight
        {
            Key = 2201,
            Position = light,
            Direction = Vector3.Normalize(new Vector3(0f, 0f, -1f) - light),
            Radiance = new Vector3(20f),
            Range = 10f,
            InnerAngle = 0.4f,
            OuterAngle = 0.7f,
            CastsShadow = true,
        }];

        // The wall where the cube's shadow falls, left of the cube.
        Vector3 Shade()
        {
            var view = gpu.View(DebugView.None);
            view.LocalLights = spots;
            view.Lights = [];
            var pixels = TestSky.Capture(gpu, view, [wall, cube], 3, out int width);
            return TestPixels.Around(pixels, width, 0.36f, 0.58f);
        }

        var shaded = Shade();
        // Moved up and out of the light's way. Only the parameter changes, so a kept shadow tile would still hold it.
        surface.Custom.Parameters[0] = new Vector4(0f, 3f, 0f, 0f);
        assets.UpdateMaterial(material, surface);
        var cleared = Shade();

        Assert.True(TestPixels.Brightness(cleared) - TestPixels.Brightness(shaded) > 10f,
            $"The shadow should leave with the cube: {cleared} after, {shaded} before.");
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    // An opaque shader that shows red, or its mesh's first channel, with the vertex part.
    private SurfaceShaderHandle Shader(bool withChannels)
    {
        string folder = Path.Combine(_root, withChannels ? "channels" : "plain");
        string name = withChannels ? "moving_channels" : "moving";
        string fragment = TestShaders.Compile(Path.Combine(folder, "fragment"), name + ".frag", $$"""
            #version 460
            #extension GL_GOOGLE_include_directive : require
            #include "surface.glsl"
            {{(withChannels ? "#include \"channels.glsl\"" : "")}}

            void main() {
                Surface surface = materialSurface();
                surface.emissive = {{(withChannels ? "inChannel0.rgb" : "vec3(0.8, 0.0, 0.0)")}};
                writeSurface(surface);
            }
            """);
        string vertex = TestShaders.Compile(Path.Combine(folder, "vertex"), name + ".surface.vert", VertexPart);
        string compiled = Path.GetDirectoryName(vertex)!;
        byte[] Part(string kind) => File.ReadAllBytes(Path.Combine(compiled, name + kind + ".spv"));
        var code = new SurfaceVertexCode(Part(".surface.vert"), Part(".surface.channels.vert"), Part(".surface.shadow.vert"));
        return gpu.Renderer.Assets.CreateSurfaceShader(File.ReadAllBytes(fragment), null, code);
    }
}
