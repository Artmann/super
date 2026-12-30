using System.Numerics;
using Rendition.Vulkan;

namespace Rendition.Gpu.Tests;

/// <summary>
/// A hidden 256 by 256 surface (see <see cref="ITestSurface"/>) and a <see cref="Rendition.Renderer"/> on it with
/// validation turned on. The tests of a lane share one, and run one at a time on it: see <see cref="GpuLanes"/>.
/// </summary>
public sealed class GpuFixture : IDisposable
{
    private const int Size = 256;

    private readonly ITestSurface _surface;
    private readonly int _width;
    private readonly int _height;

    public Renderer Renderer { get; }

    /// <summary>The Vulkan messages the validation layers have reported so far.</summary>
    public int ValidationErrors => Renderer.ValidationErrors;

    /// <summary>A plain grey material: opaque, with no textures.</summary>
    public MaterialHandle Matte { get; }

    internal VulkanContext Context => Renderer.FrameParts.SceneStores.Vulkan!.Context;

    public GpuFixture()
        : this(disableRayTracing: false)
    {
    }

    /// <summary>
    /// A fixture of its own, alongside the shared one. Pass true to make its device without ray queries, or to
    /// make a renderer that can swap in shaders compiled again. <paramref name="size"/> is how many pixels across and
    /// down its surface is asked to be. With <paramref name="disableMultiview"/> the cube captures draw a face a pass,
    /// as they do in the browser. <paramref name="gpuPriority"/> is the priority its queue asks for.
    /// </summary>
    internal GpuFixture(bool disableRayTracing, bool liveShaders = false, int size = Size, bool disableMultiview = false,
        GpuPriority gpuPriority = GpuPriority.Normal)
    {
        _surface = ITestSurface.Create(size);
        _width = _surface.Width;
        _height = _surface.Height;
        try
        {
            Renderer = new Renderer(new RendererOptions
            {
                Surface = _surface.Surface,
                // Named, so a machine without Vulkan fails here rather than drawing every test with Direct3D 12.
                Backend = GpuBackend.Vulkan,
                Width = _width,
                Height = _height,
                EnableValidation = true,
                // Nobody watches this window, and waiting for the screen takes longer than drawing most of the frames.
                DisableVsync = true,
                DisableRayTracing = disableRayTracing,
                DisableMultiview = disableMultiview,
                LiveShaders = liveShaders,
                GpuPriority = gpuPriority,
            });
            // Most tests draw an area live and then with its bake at one fixed time, which a fade would keep live, and
            // the renderer is shared, so a fade would tie each test to the ones before it. BakeFadeGpuTests turn it on.
            Renderer.Baking.FadeSeconds = 0f;
            Matte = Renderer.Assets.CreateMaterial(new Material { BaseColor = new Vector4(0.5f, 0.5f, 0.5f, 1f), Roughness = 0.8f });
        }
        catch
        {
            _surface.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Renders one frame of the draws given, or of nothing, which also runs every copy waiting to ride a frame, such as
    /// a new mesh's. The effects in <paramref name="off"/> are switched off for the frame.
    /// </summary>
    public void RenderOneFrame(DrawItem[]? draws = null, DebugView debugView = DebugView.None, RenderEffects off = RenderEffects.None)
    {
        var view = View(debugView);
        view.Off = off;
        Renderer.Render(view, draws ?? []);
    }

    /// <summary>A new white metal, nearly smooth, that mirrors what's round it. The caller destroys it.</summary>
    public MaterialHandle CreateMirror() => Renderer.Assets.CreateMaterial(new Material
    {
        BaseColor = new Vector4(1f, 1f, 1f, 1f), Metallic = 1f, Roughness = 0.05f,
    });

    /// <summary>Renders one frame of nothing, as <see cref="RenderOneFrame"/> does, naming a baked space and chunks.</summary>
    public void RenderOneFrame(BakedSpace? bakedSpace, BakedChunk[] bakedChunks)
    {
        var view = View(DebugView.None);
        view.Baked.Space = bakedSpace;
        view.Baked.Chunks = bakedChunks;
        Renderer.Render(view, []);
    }

    /// <summary>Renders one frame of nothing, as <see cref="RenderOneFrame"/> does, under the sky and environment strength given.</summary>
    public void RenderOneFrame(AnalyticSky sky, float environmentIntensity)
    {
        var view = View(DebugView.None);
        view.Environment.Sky = sky;
        view.Environment.Intensity = environmentIntensity;
        Renderer.Render(view, []);
    }

    /// <summary>
    /// Renders the view, without draws, until its sky is all there. The frame after another test's sky still reads some
    /// of the old one, and the rough reflections are redrawn a third a frame.
    /// </summary>
    internal void SettleSky(FrameView view)
    {
        for (int frame = 0; frame < 4; frame++)
        {
            Renderer.Render(view, []);
        }
    }

    /// <summary>Renders one frame of the draws given, as <see cref="RenderOneFrame"/> does, and reads its pixels back.</summary>
    public byte[] CaptureOneFrame(DrawItem[]? draws = null) =>
        Renderer.Capture(View(DebugView.None), draws ?? [], out _, out _);

    /// <summary>A captured frame's colour at a point, as shares of its width and height from the top left.</summary>
    public (byte R, byte G, byte B) Pixel(byte[] pixels, float across, float down)
    {
        int at = ((int)(down * _height) * _width + (int)(across * _width)) * 4;
        return (pixels[at], pixels[at + 1], pixels[at + 2]);
    }

    /// <summary>The view every frame here is drawn from: the window's size, looking at the origin from 3 metres.</summary>
    internal FrameView View(DebugView debugView)
    {
        return new FrameView
        {
            Width = _width,
            Height = _height,
            View = Matrix4x4.CreateLookAt(new Vector3(0, 0, 3), Vector3.Zero, Vector3.UnitY),
            Projection = Projection.PerspectiveInfiniteReversedZ(MathF.PI / 4f, _width / (float)_height, 0.1f),
            CameraPosition = new Vector3(0, 0, 3),
            Picture = new PictureSettings { DebugView = debugView },
        };
    }

    public void Dispose()
    {
        Renderer.Dispose();
        _surface.Dispose();
    }
}

/// <summary>
/// Tests that draw on a shared renderer. <see cref="GpuLanes"/> deals the classes out to lanes that run at the same time,
/// each with a renderer of its own, so a test here can't rely on having the GPU, the processor or the shaders folder to
/// itself. One that must goes in <see cref="GpuAloneCollection"/>.
/// </summary>
[CollectionDefinition(Name)]
public sealed class GpuCollection : ICollectionFixture<GpuFixture>
{
    public const string Name = "GPU";
}

/// <summary>
/// Tests that need the process to themselves: they hold the GPU or the processor to a time, replace one of the engine's
/// own compiled shaders, or read what every renderer in the process counts together, such as
/// <see cref="RendererStats.DrawCalls"/>. They run one at a time on one shared renderer, once the lanes are done.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class GpuAloneCollection : ICollectionFixture<GpuFixture>
{
    public const string Name = "GPU, alone";
}
