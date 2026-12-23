using System.Numerics;

namespace Rendition.Gpu.Tests;

// A game's compute shader writes where copies of a part stand into a storage buffer, and the renderer draws them there,
// lit and casting the sun's shadow, without the CPU reading the placings back.
[Collection(GpuCollection.Name)]
[Trait("Speed", "Slow")]
[Trait("Needs", "GPU")]
public sealed class PlacedCopiesGpuTests : IDisposable
{
    private const string Kernel = "placed_copies_test.comp";

    // Everything that changes from frame to frame is off, so the picture is steady, and the light comes from the
    // environment alone.
    private const RenderEffects Steady =
        RenderEffects.All & ~(RenderEffects.Materials | RenderEffects.EnvironmentLight | RenderEffects.DepthFirst);

    private readonly InstalledShaders _shaders = new();

    public PlacedCopiesGpuTests()
    {
        // Copy i stands at x = parameters.x + i * parameters.w, at height parameters.z, scaled by parameters.y.
        _shaders.Install(Kernel, """
            #version 460
            #extension GL_GOOGLE_include_directive : require
            #include "game_compute_parameters.glsl"
            #include "placings.glsl"
            layout(local_size_x = 64) in;

            layout(std430, set = 0, binding = 1) buffer Cubes { Placing copies[]; } cubes;

            void main() {
                uint i = gl_GlobalInvocationID.x;
                if (i >= uint(cubes.copies.length())) {
                    return;
                }

                vec4 p = computeParameters.value;
                float s = p.y;
                cubes.copies[i].model = mat4(s, 0.0, 0.0, 0.0, 0.0, s, 0.0, 0.0, 0.0, 0.0, s, 0.0, p.x + float(i) * p.w, p.z, 0.0, 1.0);
                cubes.copies[i].swim = vec4(0.0);
            }
            """);
    }

    public void Dispose() => _shaders.Dispose();

    [Fact]
    public void The_last_of_two_hundred_cpu_written_ranges_survives_a_frame_and_a_partial_write()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var (red, cube) = RedCube(gpu);
        var storage = gpu.Renderer.StorageBuffers();
        var handle = storage.Create(200 * PlacedDraw.PlacingSize);
        var draws = new PlacedDraw[200];
        for (int i = 0; i < draws.Length; i++)
        {
            draws[i] = new PlacedDraw(cube, handle, 1, new Vector4(0, 0, 0, 2)) { First = i };
        }

        var view = gpu.View(DebugView.None);
        view.Off = Steady;
        view.Environment.Intensity = 1f;
        view.Extras.ShaderInputs = new FrameShaderInputs([], [], [], [], placed: draws);
        WriteCube(199, 0.7f);
        gpu.Renderer.Capture(view, [], out _, out _);
        WriteCube(0, -0.7f);
        byte[] pixels = gpu.Renderer.Capture(view, [], out _, out _);
        var left = Pixel(gpu, pixels, 0.22f, 0.5f);
        var right = Pixel(gpu, pixels, 0.78f, 0.5f);
        Assert.True(left.R > left.G + 40);
        Assert.True(right.R > right.G + 40);
        Assert.Equal(0, gpu.ValidationErrors);
        gpu.Renderer.Assets.DestroyMaterial(red);

        void WriteCube(int index, float x)
        {
            Span<byte> bytes = stackalloc byte[PlacedDraw.PlacingSize];
            bytes.Clear();
            var transform = Matrix4x4.CreateScale(0.4f) * Matrix4x4.CreateTranslation(x, 0, 0);
            System.Runtime.InteropServices.MemoryMarshal.Write(bytes, in transform);
            storage.Write(handle, index * PlacedDraw.PlacingSize, bytes);
        }
    }

    [Fact]
    public void Copies_a_compute_shader_placed_are_drawn_where_it_put_them()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var (red, cube) = RedCube(gpu);
        var placings = gpu.Renderer.StorageBuffers().Create(2 * PlacedDraw.PlacingSize);

        // One cube left of the middle and one right of it, nothing between them.
        byte[] pixels = Capture(gpu, Steady, [], new PlacedDraw(cube, placings, 2, new Vector4(0f, 0f, 0f, 2f)), new Vector4(-0.7f, 0.4f, 0f, 1.4f));

        var left = Pixel(gpu, pixels, 0.22f, 0.5f);
        var right = Pixel(gpu, pixels, 0.78f, 0.5f);
        var middle = Pixel(gpu, pixels, 0.5f, 0.5f);
        Assert.True(left.R > left.G + 40, $"Left of the middle reads {left}, which isn't the red cube.");
        Assert.True(right.R > right.G + 40, $"Right of the middle reads {right}, which isn't the red cube.");
        Assert.False(middle.R > middle.G + 40, $"The middle reads {middle}, but no cube stands there.");
        Assert.Equal(0, gpu.ValidationErrors);
        gpu.Renderer.Assets.DestroyMaterial(red);
    }

    [Fact]
    public void Draws_of_one_buffer_each_take_their_own_range()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var (red, cube) = RedCube(gpu);
        var placings = gpu.Renderer.StorageBuffers().Create(2 * PlacedDraw.PlacingSize);
        var bounds = new Vector4(0f, 0f, 0f, 2f);

        // The left copy drawn tinted to keep only green, the right one as it is, red.
        var view = gpu.View(DebugView.None);
        view.Off = Steady;
        view.Environment.Intensity = 1f;
        FrameShaderBuffer[] buffers = [new("cubes", placings)];
        FrameComputeDispatch[] place = [new(Kernel, null, new ComputeGroups(1), new Vector4(-0.7f, 0.4f, 0f, 1.4f))];
        PlacedDraw[] placed =
        [
            new PlacedDraw(cube with { Tint = new Vector3(0f, 8f, 0f) }, placings, 1, bounds),
            new PlacedDraw(cube, placings, 1, bounds) { First = 1 },
        ];
        view.Extras.ShaderInputs = new FrameShaderInputs([], [], place, buffers, placed: placed);
        byte[] pixels = gpu.Renderer.Capture(view, [], out _, out _);

        var left = Pixel(gpu, pixels, 0.22f, 0.5f);
        var right = Pixel(gpu, pixels, 0.78f, 0.5f);
        Assert.True(left.G > left.R + 40, $"Left of the middle reads {left}, which isn't the first copy tinted green.");
        Assert.True(right.R > right.G + 40, $"Right of the middle reads {right}, which isn't the second copy in red.");
        Assert.Equal(0, gpu.ValidationErrors);
        gpu.Renderer.Assets.DestroyMaterial(red);
    }

    [Fact]
    public void A_placed_draw_whose_bounds_are_out_of_view_is_skipped()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var (red, cube) = RedCube(gpu);
        var placings = gpu.Renderer.StorageBuffers().Create(2 * PlacedDraw.PlacingSize);

        // The copies stand where the camera sees them, but the bounds say they are far behind it. Culling is on.
        byte[] pixels = Capture(gpu, Steady & ~RenderEffects.Culling, [], new PlacedDraw(cube, placings, 2, new Vector4(0f, 0f, 50f, 1f)), new Vector4(-0.7f, 0.4f, 0f, 1.4f));

        var left = Pixel(gpu, pixels, 0.22f, 0.5f);
        Assert.False(left.R > left.G + 40, $"Left of the middle reads {left}, but the draw was out of view.");
        Assert.Equal(0, gpu.ValidationErrors);
        gpu.Renderer.Assets.DestroyMaterial(red);
    }

    [Fact]
    public void A_scaled_copy_whose_middle_is_out_of_view_but_whose_body_reaches_in_is_drawn()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var (red, cube) = RedCube(gpu);
        var placings = gpu.Renderer.StorageBuffers().Create(PlacedDraw.PlacingSize);

        // A cube 2.4 m wide whose middle is past the left edge, x = -2, reaching in to x = -0.8. Its own ball, unscaled,
        // would end left of the edge. Culling is on, copy by copy.
        byte[] pixels = Capture(gpu, Steady & ~RenderEffects.Culling, [], new PlacedDraw(cube, placings, 1, new Vector4(0f, 0f, 0f, 4f)), new Vector4(-2f, 2.4f, 0f, 0f));

        var edge = Pixel(gpu, pixels, 0.08f, 0.5f);
        Assert.True(edge.R > edge.G + 40, $"The left edge reads {edge}, which isn't the red cube reaching into view.");
        Assert.Equal(0, gpu.ValidationErrors);
        gpu.Renderer.Assets.DestroyMaterial(red);
    }

    [Fact]
    public void Copies_past_their_fade_s_end_are_not_drawn()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var (red, cube) = RedCube(gpu);
        var placings = gpu.Renderer.StorageBuffers().Create(2 * PlacedDraw.PlacingSize);

        // The camera is 3 m from the copies, and they fade out by 2 m. Culling is on, copy by copy.
        var faded = new PlacedDraw(cube with { Fade = new DistanceFade(1f, 2f) }, placings, 2, new Vector4(0f, 0f, 0f, 2f));
        byte[] pixels = Capture(gpu, Steady & ~RenderEffects.Culling, [], faded, new Vector4(-0.7f, 0.4f, 0f, 1.4f));

        var left = Pixel(gpu, pixels, 0.22f, 0.5f);
        Assert.False(left.R > left.G + 40, $"Left of the middle reads {left}, but the copies had faded away.");
        Assert.Equal(0, gpu.ValidationErrors);
        gpu.Renderer.Assets.DestroyMaterial(red);
    }

    [Fact]
    public void Placed_copies_cast_the_sun_s_shadow()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var (red, cube) = RedCube(gpu);
        var (vertices, indices) = TestMeshes.Quad();
        var wall = gpu.Renderer.Assets.CreateDrawItem(vertices, indices, gpu.Matte) with
        {
            Transform = Matrix4x4.CreateScale(8f) * Matrix4x4.CreateTranslation(0f, 0f, -1f),
        };
        var placings = gpu.Renderer.StorageBuffers().Create(PlacedDraw.PlacingSize);
        var sunShadows = Steady & ~RenderEffects.SunShadows;

        // The sun shines from the right and in front, so a cube at x = 0.6 throws its shadow a metre left on the wall
        // a metre behind it, at x = -0.4, where the camera sees the wall past the cube.
        var placed = new PlacedDraw(cube, placings, 1, new Vector4(0.6f, 0f, 0f, 1f));
        var parameters = new Vector4(0.6f, 0.4f, 0f, 0f);
        byte[] lit = Capture(gpu, sunShadows, [wall], null, parameters);
        byte[] shaded = Capture(gpu, sunShadows, [wall], placed, parameters);

        var before = Pixel(gpu, lit, 0.38f, 0.5f);
        var after = Pixel(gpu, shaded, 0.38f, 0.5f);
        Assert.True(after.G + 30 < before.G, $"The wall where the shadow falls reads {after} with the cube and {before} without it.");
        Assert.Equal(0, gpu.ValidationErrors);
        gpu.Renderer.Assets.DestroyMesh(wall.Mesh);
        gpu.Renderer.Assets.DestroyMaterial(red);
    }

    [Fact]
    public void A_placed_draw_of_more_copies_than_its_buffer_holds_throws_before_drawing()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var (red, cube) = RedCube(gpu);
        var placings = gpu.Renderer.StorageBuffers().Create(2 * PlacedDraw.PlacingSize);

        var error = Assert.Throws<ArgumentException>(
            () => Capture(gpu, Steady, [], new PlacedDraw(cube, placings, 3, new Vector4(0f, 0f, 0f, 2f)), Vector4.Zero));

        Assert.Equal("A placed draw draws from 1 copy to as many as its buffer of 160 bytes holds, 2, not 3 from placing 0.", error.Message);
        gpu.Renderer.Assets.DestroyMaterial(red);
    }

    private static (MaterialHandle Red, DrawItem Cube) RedCube(GpuFixture gpu)
    {
        var (vertices, indices) = TestMeshes.Cube();
        var red = gpu.Renderer.Assets.CreateMaterial(new Material { BaseColor = new Vector4(0.8f, 0.1f, 0.1f, 1f), Roughness = 0.8f });
        return (red, gpu.Renderer.Assets.CreateDrawItem(vertices, indices, red));
    }

    // A frame in which the kernel places the copies with `parameters`, then the placed draw, if any, draws them.
    private static byte[] Capture(GpuFixture gpu, RenderEffects off, DrawItem[] draws, PlacedDraw? placed, Vector4 parameters)
    {
        var view = gpu.View(DebugView.None);
        view.Off = off;
        view.Environment.Intensity = 1f;
        view.Lights = new DirectionalLight[]
        {
            new() { Direction = Vector3.Normalize(new Vector3(1f, 0f, 1f)), Radiance = new Vector3(3f), CastsShadow = true },
        };
        view.Shadows = new ShadowSettings { Radius = 6f, LightAngle = 0.01f };
        if (placed is { } draw)
        {
            FrameShaderBuffer[] buffers = [new("cubes", draw.Placings)];
            FrameComputeDispatch[] place = [new(Kernel, null, new ComputeGroups(1), parameters)];
            PlacedDraw[] placedDraws = [draw];
            view.Extras.ShaderInputs = new FrameShaderInputs([], [], place, buffers, placed: placedDraws);
        }

        return gpu.Renderer.Capture(view, draws, out _, out _);
    }

    private static (byte R, byte G, byte B) Pixel(GpuFixture gpu, byte[] pixels, float across, float down) => gpu.Pixel(pixels, across, down);
}
