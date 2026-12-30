using System.Numerics;

namespace Rendition.Gpu.Tests;

// A grey cube, scaled and placed by a transform, for a test that needs something in front of the sky.
internal sealed class TestWall : IDisposable
{
    private readonly GpuFixture _gpu;
    private readonly MeshHandle _cube;

    public TestWall(GpuFixture gpu, Matrix4x4 transform)
    {
        _gpu = gpu;
        var (vertices, indices) = TestMeshes.Cube();
        _cube = gpu.Renderer.Assets.CreateMesh(vertices, indices);
        gpu.RenderOneFrame(); // Uploads the mesh.
        Draws =
        [
            new DrawItem
            {
                Mesh = _cube,
                IndexCount = (uint)indices.Length,
                Material = gpu.Matte,
                Transform = transform,
            },
        ];
    }

    public DrawItem[] Draws { get; }

    // A wall from x = 0 to 8, five metres away, covering the right half of a picture looking down -Z.
    public static TestWall RightHalf(GpuFixture gpu) =>
        new(gpu, Matrix4x4.CreateScale(8f, 40f, 0.1f) * Matrix4x4.CreateTranslation(4f, 0f, -5f));

    // A wall four metres across facing the camera, its front a metre behind the origin.
    public static TestWall Facing(GpuFixture gpu) =>
        new(gpu, Matrix4x4.CreateScale(4f, 4f, 0.1f) * Matrix4x4.CreateTranslation(0f, 0f, -1.05f));

    // The frame's pixels, lit by the local lights given and nothing else unless the change says so. Without the light
    // probes and temporal anti-aliasing, which build up over many frames, so one frame doesn't depend on those before it.
    public static byte[] Shade(GpuFixture gpu, DrawItem[] draws, LocalLight[] lights, Func<FrameView, FrameView>? change = null)
    {
        var view = gpu.View(DebugView.None);
        view.LocalLights = lights;
        view.Lights = [];
        view.Off = RenderEffects.LightProbes | RenderEffects.AntiAliasing;
        return gpu.Renderer.Capture(change is null ? view : change(view), draws, out _, out _);
    }

    // A card 0.4 metres square, a quarter of a metre in front of a Facing wall and half a metre left of its middle, of
    // the wall's material unless another is given. The sun of ShadeInSun shadows the wall's middle with it.
    public DrawItem Card(MaterialHandle? material = null) => Draws[0] with
    {
        Material = material ?? Draws[0].Material,
        Transform = Matrix4x4.CreateScale(0.4f, 0.4f, 0.02f) * Matrix4x4.CreateTranslation(-0.5f, 0f, -0.75f),
    };

    // The frame's pixels lit by a sun from the left that casts a shadow, sunSize wide, and nothing else.
    public static byte[] ShadeInSun(GpuFixture gpu, DrawItem[] draws, float sunSize)
    {
        DirectionalLight[] sun =
        [
            new() { Direction = Vector3.Normalize(new Vector3(-1f, 0f, 0.5f)), Radiance = new Vector3(3f), CastsShadow = true },
        ];
        return Shade(gpu, draws, [], view =>
        {
            view.Lights = sun;
            view.Shadows = new ShadowSettings { Radius = 4f, LightAngle = sunSize };
            return view;
        });
    }

    public void Dispose() => _gpu.Renderer.Assets.DestroyMesh(_cube);
}
