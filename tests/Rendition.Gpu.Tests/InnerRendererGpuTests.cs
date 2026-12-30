using System.Diagnostics;
using System.Numerics;
using Xunit.Abstractions;

namespace Rendition.Gpu.Tests;

// An inner renderer draws a scene of its own into a picture, which a screen in front of the outer renderer's camera
// shows as its glow. The outer scene has only the screen. The inner scene has only a glowing wall, red or green.
[Collection(GpuAloneCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class InnerRendererGpuTests(ITestOutputHelper output)
{
    private const int Size = 128;

    [Fact]
    public void A_screen_shows_the_scene_an_inner_renderer_draws()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        using var scene = new Scene(gpu);

        var before = Middle(scene.ShootOuter());
        scene.DrawInner(new Vector3(1f, 0f, 0f));
        var red = Middle(scene.ShootOuter());
        scene.DrawInner(new Vector3(0f, 1f, 0f));
        var green = Middle(scene.ShootOuter());

        Assert.True(TestPixels.Brightness(before) < 4f, $"Before the inner renderer drew, the screen shows {TestPixels.Show(before)}.");
        Assert.True(red.X > 80f && red.X > 4f * red.Y, $"With a red wall in the inner scene, the screen shows {TestPixels.Show(red)}.");
        Assert.True(green.Y > 80f && green.Y > 4f * green.X, $"With a green wall in the inner scene, the screen shows {TestPixels.Show(green)}.");
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void Both_renderers_draw_frame_after_frame_without_a_validation_message()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        using var scene = new Scene(gpu);

        var shown = Vector3.Zero;
        for (int frame = 0; frame < 12; frame++)
        {
            scene.DrawInner(new Vector3(1f, 0f, 0f));
            shown = Middle(scene.ShootOuter());
        }

        Assert.True(shown.X > 80f && shown.X > 4f * shown.Y, $"After twelve frames of each, the screen shows {TestPixels.Show(shown)}.");
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void A_frame_of_another_size_makes_the_picture_again_where_the_screen_already_looks()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        using var scene = new Scene(gpu);
        scene.DrawInner(new Vector3(1f, 0f, 0f));
        scene.ShootOuter();

        scene.CaptureInner(new Vector3(0f, 1f, 0f), 300, 200, out int width, out int height);
        var larger = Middle(scene.ShootOuter());
        scene.DrawInner(new Vector3(1f, 0f, 0f), 40, 70);
        var smaller = Middle(scene.ShootOuter());

        Assert.Equal((300, 200), (width, height));
        Assert.True(larger.Y > 80f && larger.Y > 4f * larger.X, $"After a larger green frame, the screen shows {TestPixels.Show(larger)}.");
        Assert.True(smaller.X > 80f && smaller.X > 4f * smaller.Y, $"After a smaller red frame, the screen shows {TestPixels.Show(smaller)}.");
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void An_inner_renderers_own_frame_can_be_captured()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        using var scene = new Scene(gpu);

        var seen = Middle(scene.CaptureInner(new Vector3(1f, 0f, 0f)));

        Assert.True(seen.X > 80f && seen.X > 4f * seen.Y, $"The inner renderer's own frame shows {TestPixels.Show(seen)}.");
        Assert.Equal(0, gpu.ValidationErrors);
    }

    [Fact]
    public void An_inner_renderer_goes_while_the_outer_one_draws_on()
    {
        using var gpu = new GpuFixture(disableRayTracing: true);
        var scene = new Scene(gpu);
        scene.DrawInner(new Vector3(1f, 0f, 0f));
        scene.ShootOuter();

        scene.Dispose();
        gpu.RenderOneFrame();
        gpu.RenderOneFrame();
        gpu.RenderOneFrame();

        Assert.Equal(0, gpu.ValidationErrors);
    }

    // Not a test of behaviour: says what an inner renderer costs to make and to draw, without validation, beside what
    // the outer renderer costs.
    [Fact]
    public void Says_how_long_an_inner_renderer_takes_to_make()
    {
        using var surface = ITestSurface.Create(256);
        var clock = Stopwatch.StartNew();
        using var outer = new Renderer(new RendererOptions
        {
            Surface = surface.Surface, Backend = GpuBackend.Vulkan, Width = surface.Width, Height = surface.Height,
            DisableVsync = true, DisableRayTracing = true,
        });
        double outerMade = clock.Elapsed.TotalMilliseconds;
        var (width, height) = (surface.Width, surface.Height);
        clock.Restart();
        outer.Render(Plain(width, height), []);
        double outerFirst = clock.Elapsed.TotalMilliseconds;
        double outerLater = Frames(() => outer.Render(Plain(width, height), []));

        clock.Restart();
        var inner = InnerRenderers.Create(outer, new InnerRendererOptions(256, 256), out var picture);
        double made = clock.Elapsed.TotalMilliseconds;
        clock.Restart();
        inner.Render(Plain(256, 256), []);
        double first = clock.Elapsed.TotalMilliseconds;
        double later = Frames(() => inner.Render(Plain(256, 256), []));
        double both = Frames(() =>
        {
            inner.Render(Plain(256, 256), []);
            outer.Render(Plain(width, height), []);
        });
        clock.Restart();
        for (int frame = 0; frame < 20; frame++)
        {
            inner.Render(Plain(1000 + frame, 700), []);
        }

        double resized = clock.Elapsed.TotalMilliseconds / 20;
        clock.Restart();
        inner.Dispose();
        outer.Assets.DestroyTexture(picture);
        double gone = clock.Elapsed.TotalMilliseconds;

        output.WriteLine($"Outer: made in {outerMade:F0} ms, first frame {outerFirst:F0} ms, later frames {outerLater:F2} ms each.");
        output.WriteLine($"Inner: made in {made:F0} ms, first frame {first:F0} ms, later frames {later:F2} ms each, disposed in {gone:F0} ms.");
        output.WriteLine($"Inner, each frame of another size, about 1000x700: {resized:F1} ms.");
        output.WriteLine($"Both a frame: {both:F2} ms.");
    }

    private static FrameView Plain(int width, int height) => new()
    {
        Width = width, Height = height,
        View = Matrix4x4.CreateLookAt(new Vector3(0, 0, 3), Vector3.Zero, Vector3.UnitY),
        Projection = Projection.PerspectiveInfiniteReversedZ(MathF.PI / 4f, width / (float)height, 0.1f),
        CameraPosition = new Vector3(0, 0, 3),
    };

    private static double Frames(Action draw)
    {
        var clock = Stopwatch.StartNew();
        for (int frame = 0; frame < 60; frame++)
        {
            draw();
        }

        return clock.Elapsed.TotalMilliseconds / 60;
    }

    // The mean colour of the middle of a square picture.
    private static Vector3 Middle(byte[] pixels)
    {
        int size = (int)MathF.Sqrt(pixels.Length / 4);
        return TestPixels.Around(pixels, size, 0.5f, 0.5f);
    }

    private sealed class Scene : IDisposable
    {
        private readonly GpuFixture _gpu;
        private readonly TestWall _wall;
        private readonly TextureHandle _picture;
        private readonly MaterialHandle _screen;
        private readonly Renderer _inner;
        private readonly MeshHandle _innerCube;
        private readonly uint _innerIndices;
        private readonly Dictionary<Vector3, MaterialHandle> _glows = [];
        private readonly DrawItem[] _draws;

        public Scene(GpuFixture gpu)
        {
            _gpu = gpu;
            _inner = InnerRenderers.Create(gpu.Renderer, new InnerRendererOptions(Size, Size), out _picture);
            _inner.Baking.FadeSeconds = 0f;
            var black = new Vector4(0f, 0f, 0f, 1f);
            _screen = gpu.Renderer.Assets.CreateMaterial(new Material
            {
                BaseColor = black, Roughness = 1f, Emissive = Vector3.One, Textures = new MaterialTextures { Emissive = _picture },
            });
            _wall = TestWall.Facing(gpu);
            _draws = [_wall.Draws[0] with { Material = _screen }];
            var (vertices, indices) = TestMeshes.Cube();
            _innerCube = _inner.Assets.CreateMesh(vertices, indices);
            _innerIndices = (uint)indices.Length;
        }

        // The outer renderer's picture, with the screen in its middle.
        public byte[] ShootOuter()
        {
            var view = _gpu.View(DebugView.None);
            view.Lights = [];
            return _gpu.Renderer.Capture(view, _draws, out _, out _);
        }

        // A frame of the inner renderer, looking at a wall that glows in a colour.
        public void DrawInner(Vector3 glow, int width = Size, int height = Size) => _inner.Render(InnerView(width, height), InnerDraws(glow));

        // The same frame, read back from the inner renderer.
        public byte[] CaptureInner(Vector3 glow) => CaptureInner(glow, Size, Size, out _, out _);

        // A frame of another size, read back with the size it came out at.
        public byte[] CaptureInner(Vector3 glow, int width, int height, out int capturedWidth, out int capturedHeight) =>
            _inner.Capture(InnerView(width, height), InnerDraws(glow), out capturedWidth, out capturedHeight);

        private static FrameView InnerView(int width, int height) => new()
        {
            Width = width,
            Height = height,
            View = Matrix4x4.CreateLookAt(new Vector3(0, 0, 3), Vector3.Zero, Vector3.UnitY),
            Projection = Projection.PerspectiveInfiniteReversedZ(MathF.PI / 4f, width / (float)height, 0.1f),
            CameraPosition = new Vector3(0, 0, 3),
            Lights = [],
        };

        private DrawItem[] InnerDraws(Vector3 glow)
        {
            if (!_glows.TryGetValue(glow, out var material))
            {
                material = _inner.Assets.CreateMaterial(new Material { BaseColor = new Vector4(0f, 0f, 0f, 1f), Roughness = 1f, Emissive = glow });
                _glows.Add(glow, material);
            }

            return
            [
                new DrawItem
                {
                    Mesh = _innerCube,
                    IndexCount = _innerIndices,
                    Material = material,
                    Transform = Matrix4x4.CreateScale(8f, 8f, 0.1f) * Matrix4x4.CreateTranslation(0f, 0f, -1.05f),
                },
            ];
        }

        public void Dispose()
        {
            _inner.Dispose();
            _gpu.Renderer.Assets.DestroyTexture(_picture);
            _wall.Dispose();
        }
    }
}
