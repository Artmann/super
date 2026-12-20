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
    public void A_vertex_part_sets_the_uvs_its_fragment_part_reads()
    {
        int errors = gpu.ValidationErrors;
        var assets = gpu.Renderer.Assets;
        string folder = Path.Combine(_root, Guid.NewGuid().ToString("N"));
        string fragment = TestShaders.Compile(Path.Combine(folder, "fragment"), "uvs.frag", """
            #version 460
            #extension GL_GOOGLE_include_directive : require
            #include "surface.glsl"

            void main() {
                Surface surface = materialSurface();
                surface.emissive = vec3(inUv.x, inUv2.x, 0.0);
                writeSurface(surface);
            }
            """);
        string vertex = TestShaders.Compile(Path.Combine(folder, "vertex"), "uvs.surface.vert", """
            #version 460
            #extension GL_GOOGLE_include_directive : require
            #define SURFACE_VERTEX_UVS
            #include "surface_vertex.glsl"

            vec3 vertexOffset(SurfaceVertex vertex) {
                return vec3(0.0);
            }

            void vertexUvs(SurfaceVertex vertex, inout vec2 uv, inout vec2 uv2) {
                uv = shaderParameter(0).xy;
                uv2 = shaderParameter(0).zw;
            }
            """);
        string compiled = Path.GetDirectoryName(vertex)!;
        byte[] Part(string kind) => File.ReadAllBytes(Path.Combine(compiled, "uvs" + kind + ".spv"));
        var code = new SurfaceVertexCode(Part(".surface.vert"), Part(".surface.channels.vert"), Part(".surface.shadow.vert"));
        var surface = new Material { BaseColor = new Vector4(0f, 0f, 0f, 1f), Roughness = 1f };
        surface.Custom.Shader = assets.CreateSurfaceShader(File.ReadAllBytes(fragment), null, code);
        var material = assets.CreateMaterial(surface);
        var (vertices, indices) = TestMeshes.Quad();
        var quad = assets.CreateDrawItem(vertices, indices, material);
        var view = gpu.View(DebugView.None);
        view.Lights = [];
        view.Off = RenderEffects.All & ~(RenderEffects.Materials | RenderEffects.Emissive);

        surface.Custom.Parameters[0] = new Vector4(0.8f, 0f, 0f, 0f);
        assets.UpdateMaterial(material, surface);
        var first = TestPixels.Around(TestSky.Capture(gpu, view, [quad], 2, out int width), width, 0.5f, 0.5f);
        surface.Custom.Parameters[0] = new Vector4(0f, 0f, 0.8f, 0f);
        assets.UpdateMaterial(material, surface);
        var second = TestPixels.Around(TestSky.Capture(gpu, view, [quad], 2, out width), width, 0.5f, 0.5f);

        Assert.True(first.X > first.Y + 100f, $"The first UV set should show red: {first}.");
        Assert.True(second.Y > second.X + 100f, $"The second UV set should show green: {second}.");
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_shadow_follows_the_vertices_its_caster_s_vertex_part_moves() =>
        AssertShadowFollows(Shader(withChannels: false));

    // The G-buffer and the shadow maps number their shaders together, which a failed one mustn't upset.
    [Fact]
    public void A_vertex_part_that_can_t_be_built_leaves_the_next_one_s_shadow_working()
    {
        var (fragment, part) = Compiled(withChannels: false);
        Assert.ThrowsAny<Exception>(() => gpu.Renderer.Assets.CreateSurfaceShader(fragment, null, part with { Shadow = [] }));

        AssertShadowFollows(Shader(withChannels: false));
    }

    // A saved vertex part may read attributes the one before it didn't, which its shadow pipeline then has to supply.
    [Fact]
    public void A_vertex_part_saved_to_read_more_is_given_it_in_the_shadow_maps_too()
    {
        const string name = "reload_test_moving";
        var (fragment, part) = Compiled(withChannels: false);
        var (_, reading) = Compiled(withChannels: false, "shaderParameter(0).xyz * (1.0 + (vertex.uv.x + vertex.uv2.x + vertex.normal.x) * shaderParameter(1).x)");
        string[] files = [.. new[] { ".surface.vert", ".surface.channels.vert", ".surface.shadow.vert" }
            .Select(kind => Path.Combine(ShaderWatch.DefaultFolder, name + kind + ".spv"))];
        // A rebuild reads the fragment part from its file too.
        string fragmentFile = Path.Combine(ShaderWatch.DefaultFolder, name + ".frag.spv");
        void Save(SurfaceVertexCode code)
        {
            File.WriteAllBytes(files[0], code.Plain);
            File.WriteAllBytes(files[1], code.Channels);
            File.WriteAllBytes(files[2], code.Shadow);
        }

        try
        {
            File.WriteAllBytes(fragmentFile, fragment);
            Save(part);
            using var live = new GpuFixture(disableRayTracing: false, liveShaders: true);
            var shader = live.Renderer.Assets.CreateSurfaceShader(fragment, name + ".frag", part);
            var (spots, draws) = ShadowScene(live, shader, out _);
            live.Renderer.Render(Lit(live, spots), draws);

            Save(reading);
            int built = live.Renderer.Assets.ReloadShaders(
                new HashSet<string> { name + ".surface.vert", name + ".surface.shadow.vert" });
            live.Renderer.Render(Lit(live, spots), draws);

            Assert.True(built > 0, "No pipeline was built again for the vertex part.");
            Assert.Equal(0, live.ValidationErrors);
        }
        finally
        {
            foreach (string file in files.Append(fragmentFile))
            {
                File.Delete(file);
            }
        }
    }

    // A shader with a vertex part has its casters' tiles drawn every frame, unless the frame holds it still.
    [Fact]
    public void A_shadow_tile_is_kept_while_its_caster_s_vertex_part_is_held_still()
    {
        int errors = gpu.ValidationErrors;
        var shader = Shader(withChannels: false);
        var (spots, draws) = ShadowScene(gpu, shader, out var move);
        SurfaceShaderHandle[] still = [shader];
        (int Drawn, int Kept) Frame(bool held)
        {
            var view = Lit(gpu, spots);
            view.Extras.ShaderInputs = new FrameShaderInputs([], []) { Still = held ? still : [] };
            gpu.Renderer.Render(view, draws);
            return gpu.Renderer.Stats.ShadowTiles;
        }

        gpu.Renderer.Settings.MeasureGpu = true;
        try
        {
            Frame(held: false);
            var moving = Frame(held: false);
            var stopping = Frame(held: true);
            var resting = Frame(held: true);
            var again = Frame(held: false);

            Assert.Equal((1, 0), moving);
            Assert.Equal((1, 0), stopping);
            Assert.Equal((0, 1), resting);
            Assert.Equal((1, 0), again);
        }
        finally
        {
            gpu.Renderer.Settings.MeasureGpu = false;
        }

        // The wall where the cube's shadow falls while the cube is where its mesh is, left of the cube.
        float Shade(bool held)
        {
            var view = Lit(gpu, spots);
            view.Extras.ShaderInputs = new FrameShaderInputs([], []) { Still = held ? still : [] };
            var pixels = TestSky.Capture(gpu, view, draws, 3, out int width);
            return TestPixels.Brightness(TestPixels.Around(pixels, width, 0.36f, 0.58f));
        }

        float shaded = Shade(held: false);
        // Moved up and out of the light's way, then held there: the tile drawn when the shader stops has the vertices
        // where the vertex part put them, not where the mesh is.
        move(new Vector3(0f, 3f, 0f));
        float heldAway = Shade(held: true);
        // Back where the mesh is while held: only the parameter changes, so the kept tile still has no cube in it.
        move(Vector3.Zero);
        float kept = Shade(held: true);
        float followed = Shade(held: false);

        Assert.True(heldAway - shaded > 10f, $"The shadow should leave with the cube and stay away while held: {heldAway} held, {shaded} before.");
        Assert.True(kept - shaded > 10f, $"The kept tile shouldn't follow the cube back: {kept} kept, {shaded} with the shadow.");
        Assert.True(kept - followed > 10f, $"The shadow should follow the cube again once it isn't held: {followed} after, {kept} kept.");
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    internal static FrameView Lit(GpuFixture on, LocalLight[] spots)
    {
        var view = on.View(DebugView.None);
        view.LocalLights = spots;
        view.Lights = [];
        return view;
    }

    // A white wall, and before it a cube drawn with the shader, and a spot that casts shadows on them.
    internal static (LocalLight[] Spots, DrawItem[] Draws) ShadowScene(GpuFixture on, SurfaceShaderHandle shader, out Action<Vector3> move)
    {
        var assets = on.Renderer.Assets;
        var surface = new Material { BaseColor = Vector4.One, Roughness = 1f };
        surface.Custom.Shader = shader;
        var material = assets.CreateMaterial(surface);
        var (quadVertices, quadIndices) = TestMeshes.Quad();
        var (cubeVertices, cubeIndices) = TestMeshes.Cube();
        var wall = assets.CreateDrawItem(quadVertices, quadIndices, on.Matte)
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

        move = offset =>
        {
            surface.Custom.Parameters[0] = new Vector4(offset, 0f);
            assets.UpdateMaterial(material, surface);
        };
        return (spots, [wall, cube]);
    }

    private void AssertShadowFollows(SurfaceShaderHandle shader)
    {
        int errors = gpu.ValidationErrors;
        var (spots, draws) = ShadowScene(gpu, shader, out var move);

        // The wall where the cube's shadow falls, left of the cube.
        Vector3 Shade()
        {
            var pixels = TestSky.Capture(gpu, Lit(gpu, spots), draws, 3, out int width);
            return TestPixels.Around(pixels, width, 0.36f, 0.58f);
        }

        var shaded = Shade();
        // Moved up and out of the light's way. Only the parameter changes, so a kept shadow tile would still hold it.
        move(new Vector3(0f, 3f, 0f));
        var cleared = Shade();

        Assert.True(TestPixels.Brightness(cleared) - TestPixels.Brightness(shaded) > 10f,
            $"The shadow should leave with the cube: {cleared} after, {shaded} before.");
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    // An opaque shader that shows red, or its mesh's first channel, with the vertex part.
    private SurfaceShaderHandle Shader(bool withChannels)
    {
        var (fragment, part) = Compiled(withChannels);
        return gpu.Renderer.Assets.CreateSurfaceShader(fragment, null, part);
    }

    // Its fragment code, and a vertex part that moves each vertex by the offset given as GLSL.
    private (byte[] Fragment, SurfaceVertexCode Vertex) Compiled(bool withChannels, string offset = "shaderParameter(0).xyz") =>
        Compile(Path.Combine(_root, Guid.NewGuid().ToString("N")), withChannels, offset);

    internal static (byte[] Fragment, SurfaceVertexCode Vertex) Compile(string folder, bool withChannels, string offset)
    {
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
        string vertex = TestShaders.Compile(Path.Combine(folder, "vertex"), name + ".surface.vert",
            VertexPart.Replace("shaderParameter(0).xyz", offset));
        string compiled = Path.GetDirectoryName(vertex)!;
        byte[] Part(string kind) => File.ReadAllBytes(Path.Combine(compiled, name + kind + ".spv"));
        var code = new SurfaceVertexCode(Part(".surface.vert"), Part(".surface.channels.vert"), Part(".surface.shadow.vert"));
        return (File.ReadAllBytes(fragment), code);
    }
}
