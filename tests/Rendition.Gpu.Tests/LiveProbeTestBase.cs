using System.Numerics;

namespace Rendition.Gpu.Tests;

/// <summary>
/// What the light probes' tests share. Each renders a scene from <see cref="ProbeScenes"/> until the probes round the
/// camera have all been updated, and reads them back through the real lookup in probes.glsl. A test of the rasterized
/// path makes a renderer of its own without ray queries; a test of the traced path uses the shared renderer, with its
/// probes made anew. They are in several classes because a class runs in one lane (<see cref="GpuLanes"/>), and settling
/// the probes takes about a thousand frames, so in one class they would hold up the whole run.
/// </summary>
public abstract class LiveProbeTestBase(GpuFixture shared)
{
    private protected const int Size = 256;

    // Cascades 0 and 1 hold 32 by 16 by 32 probes each at High, and 32 are rasterized a frame, so they settle in about
    // 1,024 frames.
    private protected const int MaxFrames = 2000;

    // The probe view's camera: 3 m back from the origin and looking at it.
    private protected static readonly Vector3 ProbeViewCamera = new(0f, 0f, 3f);

    private protected static byte[] Capture(GpuFixture gpu, ProbeScene scene, DebugView debugView, RenderEffects off)
    {
        var view = View(scene, ProbeViewCamera);
        view.View = Matrix4x4.CreateLookAt(ProbeViewCamera, Vector3.Zero, Vector3.UnitY);
        view.Picture.DebugView = debugView;
        view.Off = off;
        byte[] pixels = gpu.Renderer.Capture(view, scene.Draws, out int width, out int height);
        Assert.Equal((Size, Size), (width, height));
        return pixels;
    }

    // The colour of the pixel a point lands on, seen from the probe view's camera.
    private protected static (int R, int G, int B) PixelAt(byte[] pixels, Vector3 point)
    {
        var viewProjection = Matrix4x4.CreateLookAt(ProbeViewCamera, Vector3.Zero, Vector3.UnitY)
            * Projection.PerspectiveInfiniteReversedZ(MathF.PI / 4f, 1f, 0.1f);
        var clip = Vector4.Transform(new Vector4(point, 1f), viewProjection);
        int x = (int)((clip.X / clip.W * 0.5f + 0.5f) * Size);
        // The projection already turns y down, as Vulkan's framebuffer runs.
        int y = (int)((clip.Y / clip.W * 0.5f + 0.5f) * Size);
        int at = (y * Size + x) * 4;
        return (pixels[at], pixels[at + 1], pixels[at + 2]);
    }

    private protected static int Budget(ProbeQuality quality, bool traced) =>
        traced ? ProbeBudget.For(quality).Traced : ProbeBudget.For(quality).Raster;

    private protected static float Luminance(Vector3 rgb) => 0.2126f * rgb.X + 0.7152f * rgb.Y + 0.0722f * rgb.Z;

    /// <summary>
    /// A renderer for one path with its probes made anew: the shared one, which traces, or one of its own without ray
    /// queries.
    /// </summary>
    private protected ProbeRenderer Open(bool traced, bool multiview = true)
    {
        if (!traced)
        {
            return new ProbeRenderer(new GpuFixture(disableRayTracing: true, disableMultiview: !multiview), owned: true);
        }

        Assert.True(shared.Renderer.Gpu.CanTrace, "This test needs a GPU that can trace rays.");
        shared.Renderer.FrameDrawer.ProbeTests.Reset();
        return new ProbeRenderer(shared, owned: false);
    }

    // Renders the scene on a renderer for the path until it settles, and samples it there. Also returns the most probes
    // any one frame updated.
    private protected (Vector3 Sample, int MostUpdated) Settled(
        bool traced, Func<GpuFixture, ProbeScene> make, Vector3 point, Vector3 normal, bool multiview = true)
    {
        using var probes = Open(traced, multiview);
        var scene = probes.Scene(make);
        int mostUpdated = Settle(probes.Gpu, scene);
        var sample = probes.Gpu.Renderer.FrameDrawer.ProbeTests.SampleIrradiance([(point, normal)])[0];
        Assert.Equal(0, probes.NewValidationErrors);
        return (sample, mostUpdated);
    }

    // The white room, with its probes updated again and again until the light bounced between its walls stops growing,
    // sampled at each point.
    private protected Vector3[] Converged(bool traced, (Vector3 Point, Vector3 Normal)[] points)
    {
        using var probes = Open(traced);
        var gpu = probes.Gpu;
        var scene = probes.Scene(ProbeScenes.WhiteRoom);
        Settle(gpu, scene);
        Bounce(gpu, scene, traced);
        var samples = gpu.Renderer.FrameDrawer.ProbeTests.SampleIrradiance(points);
        Assert.Equal(0, probes.NewValidationErrors);
        return samples;
    }

    // Updates the white room's probes again and again, until the light bounced between its walls has stopped growing.
    // Each update adds one more bounce, part of the way: in this room about three quarters of the light comes back, so
    // what is left to add shrinks by 1 - alpha / 4 an update. That is 0.875 rasterized, where alpha is 0.5, and 0.9375
    // traced, where it is 0.25, so 35 and 80 rounds each leave under 1%.
    private protected static void Bounce(GpuFixture gpu, ProbeScene scene, bool traced)
    {
        int rounds = traced ? 80 : 35;
        for (int round = 0; round < rounds; round++)
        {
            gpu.Renderer.FrameDrawer.ProbeTests.MarkDirty(new Vector3(0f, 1.5f, 0f), 2.8f);
            Settle(gpu, scene);
        }
    }

    // Renders until the probes settle, and returns the most probes any one frame updated.
    private protected static int Settle(GpuFixture gpu, ProbeScene scene)
    {
        int mostUpdated = 0;
        for (int frame = 0; frame < MaxFrames; frame++)
        {
            Render(gpu, scene, Vector3.Zero);
            mostUpdated = Math.Max(mostUpdated, gpu.Renderer.FrameParts.SceneLighting.LightProbes.UpdatesLastFrame);
            if (gpu.Renderer.ProbesSettled)
            {
                return mostUpdated;
            }
        }

        Assert.Fail($"The probes had not settled after {MaxFrames} frames.");
        return mostUpdated;
    }

    // How much a metre of fog of density 0.5 brightens the middle of the picture from the centre of the scene, in 0 to
    // 255, with the effects given off as well as those that add noise or change the exposure from frame to frame. The
    // fog is a box 1.6 metres across that stops 10 cm short of the closed box's walls, so the cells that reach past a
    // wall, lit by the sky outside it, hold none.
    private protected static float FogLight(GpuFixture gpu, ProbeScene scene, RenderEffects off)
    {
        var view = View(scene, Vector3.Zero);
        view.Off = off | RenderEffects.AntiAliasing | RenderEffects.AutoExposure | RenderEffects.Bloom;
        view.Weather.Fog = new FogSettings();
        float clear = Brightness(Settled(gpu, view, scene));
        view.Extras.FogVolumes = new FogVolumeDraw[]
        {
            new(FogShape.Box, Matrix4x4.CreateScale(1.6f) * Matrix4x4.CreateTranslation(0f, 0f, -0.2f),
                new FogVolumeSettings(0.5f) { EdgeFade = 0f }),
        };
        float fogged = Brightness(Settled(gpu, view, scene));
        return fogged - clear;
    }

    // The picture after the volumetric fog, which keeps 90% of last frame's light, has had 40 frames to settle.
    private protected static byte[] Settled(GpuFixture gpu, FrameView view, ProbeScene scene)
    {
        for (int frame = 0; frame < 40; frame++)
        {
            gpu.Renderer.Render(view, scene.Draws);
        }

        return gpu.Renderer.Capture(view, scene.Draws, out _, out _);
    }

    // The mean of the middle quarter of a picture, in 0 to 255.
    private protected static float Brightness(byte[] pixels)
    {
        float sum = 0f;
        int count = 0;
        for (int y = Size * 3 / 8; y < Size * 5 / 8; y++)
        {
            for (int x = Size * 3 / 8; x < Size * 5 / 8; x++)
            {
                int at = (y * Size + x) * 4;
                sum += pixels[at] + pixels[at + 1] + pixels[at + 2];
                count += 3;
            }
        }

        return sum / count;
    }

    private protected static void Render(GpuFixture gpu, ProbeScene scene, Vector3 camera)
    {
        gpu.Renderer.Render(View(scene, camera), scene.Draws);
    }

    private protected static FrameView View(ProbeScene scene, Vector3 camera)
    {
        var view = new FrameView
        {
            Width = Size,
            Height = Size,
            View = Matrix4x4.CreateLookAt(camera, camera - Vector3.UnitZ, Vector3.UnitY),
            Projection = Projection.PerspectiveInfiniteReversedZ(MathF.PI / 4f, 1f, 0.1f),
            CameraPosition = camera,
            LocalLights = scene.Lights,
            Lights = scene.Suns ?? [],
            Environment = new EnvironmentSettings { Intensity = scene.SkyIntensity },
            Background = new BackgroundSettings { Radiance = scene.Background },
            Weather = new WeatherSettings { Water = scene.Water },
        };

        // A sun's shadow needs a radius to reach, and without one casts none.
        if (scene.Suns is [{ CastsShadow: true }])
        {
            view.Shadows.Radius = 8f;
        }

        return view;
    }

    // Writes the eight cascade-0 probes round a point, as the lookup finds them for a normal facing up.
    private protected static void WriteAround(GpuFixture gpu, Vector3 point, Vector3 irradiance)
    {
        var cascades = gpu.Renderer.FrameParts.SceneLighting.LightProbes.Batch.Cascades;
        float spacing = ProbeCascades.Layouts(ProbeQuality.High)[0].Spacing;
        var biased = point + new Vector3(0f, 0.2f * spacing, 0f);
        var cell = new Int3(
            (int)MathF.Floor(biased.X / spacing), (int)MathF.Floor(biased.Y / spacing), (int)MathF.Floor(biased.Z / spacing));
        for (int corner = 0; corner < 8; corner++)
        {
            var at = new Int3(cell.X + (corner & 1), cell.Y + ((corner >> 1) & 1), cell.Z + ((corner >> 2) & 1));
            gpu.Renderer.FrameDrawer.ProbeTests.WriteTile(new ProbeId(0, cascades.Slot(0, at)), irradiance);
        }
    }

    /// <summary>
    /// A renderer lent to one test: its own, disposed after, or the shared one, which gets back its scenes' meshes and
    /// materials, High probes and fresh probe storage, so the tests after it start as they would have.
    /// </summary>
    private protected sealed class ProbeRenderer(GpuFixture gpu, bool owned) : IDisposable
    {
        private readonly int _errorsAtStart = gpu.ValidationErrors;
        private readonly List<ProbeScene> _scenes = [];

        public GpuFixture Gpu => gpu;

        /// <summary>The validation messages since the renderer was lent.</summary>
        public int NewValidationErrors => gpu.ValidationErrors - _errorsAtStart;

        /// <summary>Makes the scene and gives the renderer its sky, the same radiance all the way round.</summary>
        public ProbeScene Scene(Func<GpuFixture, ProbeScene> make)
        {
            var scene = make(gpu);
            _scenes.Add(scene);
            gpu.Renderer.SetEnvironment(new EnvironmentDescription { Ceiling = scene.Sky, Horizon = scene.Sky, Floor = scene.Sky });
            return scene;
        }

        public void Dispose()
        {
            if (owned)
            {
                gpu.Dispose();
                return;
            }

            var renderer = gpu.Renderer;
            foreach (var mesh in _scenes.SelectMany(scene => scene.Draws).Select(draw => draw.Mesh).Distinct())
            {
                renderer.Assets.DestroyMesh(mesh);
            }

            foreach (var material in _scenes.SelectMany(scene => scene.Draws).Select(draw => draw.Material).Distinct())
            {
                renderer.Assets.DestroyMaterial(material);
            }

            if (_scenes.Count > 0)
            {
                // The environment the renderer starts with, for the tests after this one.
                renderer.SetEnvironment(new EnvironmentDescription
                {
                    Ceiling = new Vector3(0.5f), Horizon = new Vector3(0.4f), Floor = new Vector3(0.2f),
                });
            }

            renderer.Settings.ProbeQuality = ProbeQuality.High;
            renderer.FrameParts.SceneLighting.LightProbes.UpdatesPaused = false;
            renderer.FrameDrawer.ProbeTests.Reset();
        }
    }
}
