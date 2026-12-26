using System.Numerics;
using System.Runtime.InteropServices;

namespace Rendition.Gpu.Tests;

// A frame takes a lit picture of its marked surfaces straight down, and a compute shader reads it the frame after: a
// floor four metres across with a block a metre high standing on its far corner, under a sun straight overhead.
[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class OverheadCaptureGpuTests : IDisposable
{
    private const string ReadKernel = "overhead_capture_read_test.comp";
    private const int Size = 16;

    private static readonly Vector3 Paint = new(0.5f, 0.25f, 0.125f);

    private readonly InstalledShaders _shaders = new();

    public OverheadCaptureGpuTests()
    {
        _shaders.Install(ReadKernel, """
            #version 460
            #extension GL_GOOGLE_include_directive : require
            #include "game_compute_parameters.glsl"
            layout(local_size_x = 8, local_size_y = 8) in;

            layout(set = 0, binding = 1) uniform sampler2D overheadCapture;
            layout(std430, set = 0, binding = 2) buffer Seen { vec4 value[]; } seen;

            void main() {
                ivec2 texel = ivec2(gl_GlobalInvocationID.xy);
                seen.value[texel.y * 16 + texel.x] = texelFetch(overheadCapture, texel, 0);
            }
            """);
    }

    public void Dispose() => _shaders.Dispose();

    [Fact]
    public void The_picture_holds_each_marked_surface_lit_with_x_across_z_down_and_its_height_in_alpha()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var painted = gpu.Renderer.Assets.CreateMaterial(new Material
        {
            BaseColor = new Vector4(Paint, 1f), Roughness = 0.8f, Flags = MaterialFlags.OverheadSource,
        });
        var draws = Scene(gpu, painted, roof: null);
        var seen = Capture(gpu, draws, [new DirectionalLight { Direction = Vector3.UnitY, Radiance = new Vector3(MathF.PI) }], []);

        // A sun of pi straight on shows the paint as painted. The floor's top is a metre over the capture's bottom.
        AssertNear(new Vector4(Paint, 1f), seen[4 * Size + 4], "the floor");
        // The block stands where x and z are both high: across the picture and down it.
        AssertNear(new Vector4(Paint, 2f), seen[13 * Size + 13], "the block's top");
        AssertNear(new Vector4(Paint, 1f), seen[4 * Size + 13], "the floor where only x is high");
        AssertNear(new Vector4(Paint, 1f), seen[13 * Size + 4], "the floor where only z is high");
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void The_picture_is_filled_while_the_camera_shows_the_scene_as_wireframe()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var painted = gpu.Renderer.Assets.CreateMaterial(new Material
        {
            BaseColor = new Vector4(Paint, 1f), Roughness = 0.8f, Flags = MaterialFlags.OverheadSource,
        });
        var seen = Capture(gpu, Scene(gpu, painted, roof: null), [new DirectionalLight { Direction = Vector3.UnitY, Radiance = new Vector3(MathF.PI) }], [],
            shown: DebugView.Wireframe);

        // The middles of the floor's and the block's triangles, which lines would leave empty.
        AssertNear(new Vector4(Paint, 1f), seen[4 * Size + 4], "the floor");
        AssertNear(new Vector4(Paint, 2f), seen[13 * Size + 13], "the block's top");
        Assert.Equal(0, gpu.ValidationErrors);
    }

    // A surface shader's takeSunlight and takeDaylight; see SurfaceDaylightGpuTests.
    [Theory]
    [InlineData("takeSunlight(0.5);")]
    [InlineData("takeDaylight(0.5, 1.0);")]
    public void A_surface_that_takes_half_of_the_sun_shows_half_as_bright(string line)
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        string root = Path.Combine(Path.GetTempPath(), "rendition-overhead-" + Guid.NewGuid().ToString("N"));
        try
        {
            var shader = gpu.Renderer.Assets.CreateSurfaceShader(
                File.ReadAllBytes(TestShaders.Compile(root, "half_sun.frag", TestShaders.SurfaceText(line))), "half_sun.frag");
            var painted = gpu.Renderer.Assets.CreateMaterial(new Material
            {
                BaseColor = new Vector4(Paint, 1f), Roughness = 0.8f, Flags = MaterialFlags.OverheadSource,
                Custom = new CustomSurface { Shader = shader },
            });
            var seen = Capture(gpu, Scene(gpu, painted, roof: null), [new DirectionalLight { Direction = Vector3.UnitY, Radiance = new Vector3(MathF.PI) }], []);

            AssertNear(new Vector4(Paint * 0.5f, 1f), seen[4 * Size + 4], "the floor in half the sun");
            Assert.Equal(0, gpu.ValidationErrors);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void A_light_limit_that_counts_own_light_bends_it_in_the_picture()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        string root = Path.Combine(Path.GetTempPath(), "rendition-overhead-" + Guid.NewGuid().ToString("N"));
        try
        {
            var shader = gpu.Renderer.Assets.CreateSurfaceShader(
                File.ReadAllBytes(TestShaders.Compile(root, "own_light.frag", TestShaders.SurfaceText("lightSurfaceBy(vec3(1.5));"))), "own_light.frag");
            var painted = gpu.Renderer.Assets.CreateMaterial(new Material
            {
                BaseColor = new Vector4(Paint, 1f), Roughness = 0.8f, Flags = MaterialFlags.OverheadSource,
                Custom = new CustomSurface { Shader = shader },
            });
            var limit = new LightResponse(new LightLimit(0.5f, Knee: 1f, OwnLight: true), default);
            var seen = Capture(gpu, Scene(gpu, painted, roof: null), [], [], limit);

            AssertNear(new Vector4(Paint * 0.5f, 1f), seen[4 * Size + 4], "the floor's own light held to half");
            Assert.Equal(0, gpu.ValidationErrors);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void Lights_stop_adding_up_in_the_picture_where_one_already_fills_the_limit()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var white = gpu.Renderer.Assets.CreateMaterial(new Material
        {
            BaseColor = Vector4.One, Roughness = 0.8f, Flags = MaterialFlags.OverheadSource,
        });
        var draws = Scene(gpu, white, roof: null);

        // A white light a metre over the floor brings it about 3.8 times its colour, far past where a limit of 0.5 stops
        // the lights. Eight green lights in the same place then add nothing under it: it stays white, bent to about
        // 0.44. Were they added, it would bend green, to about 0.05, 0.49, 0.05.
        var limit = new LightResponse(new LightLimit(0.5f, Knee: 0f), default);
        var spot = new Vector3(-0.875f, 1f, -0.875f);
        LocalLight[] lights =
        [
            new() { Key = 51, Position = spot, Radiance = new Vector3(12f), Range = 6f },
            .. Enumerable.Range(0, 8).Select(i => new LocalLight { Key = 52 + i, Position = spot, Radiance = new Vector3(0f, 12f, 0f), Range = 6f }),
        ];
        var one = Capture(gpu, draws, [], lights[..1], limit);
        var all = Capture(gpu, draws, [], lights, limit);

        var under = one[4 * Size + 4];
        Assert.True(under.X > 0.3f && MathF.Abs(under.X - under.Y) < 0.01f, $"One white light should light the floor white: {under}.");
        AssertNear(under, all[4 * Size + 4], "the floor under one light that fills the limit and under nine");

        // Two metres aside one light is well short of the stop, so the green ones still add up there.
        Assert.True(all[4 * Size + 12].Y - one[4 * Size + 12].Y > 0.1f,
            $"Aside the green lights should still add up: {all[4 * Size + 12]} against {one[4 * Size + 12]} for one.");
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void A_capture_is_still_read_in_the_frame_a_larger_one_is_asked_for()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var painted = gpu.Renderer.Assets.CreateMaterial(new Material
        {
            BaseColor = new Vector4(Paint, 1f), Roughness = 0.8f, Flags = MaterialFlags.OverheadSource,
        });
        var draws = Scene(gpu, painted, roof: null);
        DirectionalLight[] suns = [new DirectionalLight { Direction = Vector3.UnitY, Radiance = new Vector3(MathF.PI) }];

        // The frame that reads the capture asks for one four times the size, so the targets are made again in it.
        var seen = Capture(gpu, draws, suns, [], nextSize: Size * 4);

        AssertNear(new Vector4(Paint, 1f), seen[4 * Size + 4], "the floor");
        AssertNear(new Vector4(Paint, 2f), seen[13 * Size + 13], "the block's top");
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void A_surface_that_is_not_marked_is_left_out_and_nothing_drawn_reads_zero()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var painted = gpu.Renderer.Assets.CreateMaterial(new Material
        {
            BaseColor = new Vector4(Paint, 1f), Roughness = 0.8f, Flags = MaterialFlags.OverheadSource,
        });

        // A roof over all of it, unmarked, and no sun for it to shade: a lamp under it lights the floor instead.
        var draws = Scene(gpu, painted, roof: gpu.Matte);
        LocalLight[] lamp = [new() { Key = 41, Position = new Vector3(-1f, 1f, -1f), Radiance = new Vector3(4f), Range = 6f }];
        var seen = Capture(gpu, draws, [], lamp);

        Assert.Equal(1f, seen[4 * Size + 4].W, 0.02f);
        Assert.True(seen[4 * Size + 4].X > 0.05f, $"The lamp should light the floor under it: {seen[4 * Size + 4]}.");
        Assert.True(seen[4 * Size + 4].X > seen[4 * Size + 12].X, "The floor should be dimmer further from the lamp.");

        // Marked, the roof is all the picture sees, and with no draws at all the picture is empty.
        var covered = Capture(gpu, Scene(gpu, painted, roof: painted), [], lamp);
        Assert.Equal(4.1f, covered[4 * Size + 4].W, 0.02f);
        var empty = Capture(gpu, [], [], lamp);
        Assert.Equal(Vector4.Zero, empty[4 * Size + 4]);
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void A_capture_that_holds_nothing_is_refused()
    {
        Assert.Throws<ArgumentException>(() => new OverheadCapture(new Vector2(1f, 0f), new Vector2(1f, 2f), 5f, 0f, 16, 16).Check());
        Assert.Throws<ArgumentException>(() => new OverheadCapture(Vector2.Zero, Vector2.One, 0f, 5f, 16, 16).Check());
        Assert.Throws<ArgumentException>(() => new OverheadCapture(Vector2.Zero, Vector2.One, 5f, 0f, 0, 16).Check());
        Assert.Throws<ArgumentException>(() => new OverheadCapture(Vector2.Zero, Vector2.One, 5f, 0f, 16, OverheadCapture.MaxSize + 1).Check());
    }

    // A floor from -4 to 4 with its top at 0, a block from 1 to 2 on x and z with its top at 1, and with a roof
    // material, a roof as wide as the floor with its top at 3.1.
    private static DrawItem[] Scene(GpuFixture gpu, MaterialHandle painted, MaterialHandle? roof)
    {
        var (vertices, indices) = TestMeshes.Cube();
        var cube = gpu.Renderer.Assets.CreateMesh(vertices, indices);
        gpu.RenderOneFrame(); // Uploads the mesh.
        DrawItem Box(MaterialHandle material, Vector3 size, Vector3 centre) => new()
        {
            Mesh = cube,
            IndexCount = (uint)indices.Length,
            Material = material,
            Transform = Matrix4x4.CreateScale(size) * Matrix4x4.CreateTranslation(centre),
        };

        DrawItem[] scene =
        [
            Box(painted, new Vector3(8f, 0.2f, 8f), new Vector3(0f, -0.1f, 0f)),
            Box(painted, new Vector3(1f, 1f, 1f), new Vector3(1.5f, 0.5f, 1.5f)),
        ];
        return roof is { } material ? [.. scene, Box(material, new Vector3(8f, 0.2f, 8f), new Vector3(0f, 3f, 0f))] : scene;
    }

    // Captures the square from -2 to 2 from 5 metres up down to -1, then reads the picture back, row by row.
    private static Vector4[] Capture(GpuFixture gpu, DrawItem[] draws, DirectionalLight[] suns, LocalLight[] lamps, LightResponse response = default,
        int nextSize = 0, DebugView shown = DebugView.None)
    {
        var storage = gpu.Renderer.StorageBuffers();
        var buffer = storage.Create(Size * Size * 4 * sizeof(float), readable: true);
        var view = gpu.View(shown);
        view.Lights = suns;
        view.LocalLights = lamps;
        view.Picture.LightResponse = response;
        view.Extras.OverheadCapture = new OverheadCapture(new Vector2(-2f), new Vector2(2f), 5f, -1f, Size, Size);
        gpu.Renderer.Render(view, draws);

        // The frame after reads what that one drew.
        FrameComputeDispatch[] commands = [new(ReadKernel, null, new ComputeGroups(2, 2), default)];
        FrameShaderBuffer[] buffers = [new("seen", buffer)];
        StorageBufferHandle[] readBacks = [buffer];
        view.Extras.OverheadCapture = nextSize > 0 ? new OverheadCapture(new Vector2(-2f), new Vector2(2f), 5f, -1f, nextSize, nextSize) : null;
        view.Extras.ShaderInputs = new FrameShaderInputs([], [], commands, buffers, readBacks);
        gpu.Renderer.Render(view, draws);

        view.Extras.OverheadCapture = null;
        view.Extras.ShaderInputs = default;
        var seen = new Vector4[Size * Size];
        bool arrived = false;
        for (int frame = 0; frame < 8 && !arrived; frame++)
        {
            gpu.Renderer.Render(view, draws);
            arrived = storage.TryRead(buffer, MemoryMarshal.AsBytes(seen.AsSpan()), out _);
        }

        Assert.True(arrived);
        storage.Destroy(buffer);
        return seen;
    }

    private static void AssertNear(Vector4 expected, Vector4 actual, string what) =>
        Assert.True(Vector4.Distance(expected, actual) < 0.03f, $"Expected {what} to be {expected}, not {actual}.");
}
