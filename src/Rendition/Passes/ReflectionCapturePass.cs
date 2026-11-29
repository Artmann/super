using Rendition.Gpu;
using System.Numerics;
using Silk.NET.Vulkan;
using Rendition.Gpu.Vulkan;
using Rendition.Vulkan;

namespace Rendition.Passes;

/// <summary>The renderer's lists a capture draws from, and the pass that draws its sun's shadow map.</summary>
internal readonly record struct CaptureScene(List<Mesh?> Meshes, List<PartDetail> Details, ShadowPass Shadows);

/// <summary>Where the planned capture is taken from, and how bright the sky behind it is.</summary>
internal readonly record struct PlannedCapture(Vector3 Position, float EnvironmentIntensity);

/// <summary>
/// Draws the scene round one reflection probe into the six faces of a <see cref="ReflectionCaptureCube"/> in one
/// multiview pass or a pass a face, as <see cref="ProbeCapturePass"/> does for light probes, lit as reflection_capture.frag says. It is
/// all recorded into the frame, so a capture never waits for the GPU. The sun's shadow comes from a map of its own round
/// the probe's box. Like the light probes' capture it leaves out ghosts, skinned and swimming things and glass, draws
/// what sways at rest, and runs no surface shader: each material shows its own colour and glow.
/// See "Reflections" in docs/design.md.
/// </summary>
internal sealed unsafe class ReflectionCapturePass : IDisposable
{
    /// <summary>How far from a probe a draw can be and still be in its picture, in metres.</summary>
    public const float Reach = 100f;

    /// <summary>Texels across the sun shadow map round a capture.</summary>
    public const uint SunShadowResolution = 1024;

    /// <summary>How far round the middle of a probe's box its sun shadow map reaches, in the box's half-diagonals.</summary>
    public const float SunShadowReach = 2f;

    private readonly VulkanContext _context;
    private readonly VulkanGpu _gpu;
    private readonly CaptureScene _scene;
    private readonly DescriptorSetLayout _setLayout;
    private readonly DescriptorPool _pool;
    private readonly DescriptorSet _set;
    private readonly SceneList _list;
    private readonly List<PipelineVariants> _pipelines = [];
    private readonly CubeCapture _faces;
    private readonly List<int> _kept = [];
    private readonly ProbeSunShadow _sun;
    private PlannedCapture _planned;

    /// <summary>Makes the pass, its capture cube and its sun shadow map. See <see cref="ReflectionCaptureCube"/> for <paramref name="sky"/>.</summary>
    public ReflectionCapturePass(
        (VulkanContext Context, VulkanGpu Gpu) device, DescriptorSetLayout frameSetLayout, ResourceTable resources, CaptureScene scene,
        ViewId sky)
    {
        var context = device.Context;
        _context = context;
        _gpu = device.Gpu;
        _scene = scene;
        Cube = new ReflectionCaptureCube(device, sky);
        var materials = resources.Materials;
        _sun = new ProbeSunShadow(device.Gpu, material => materials[material].Flags, SunShadowResolution);

        _setLayout = context.CreateSetLayout(LitCaptureSet.Bindings);
        _pool = context.CreateDescriptorPool(1, new DescriptorPoolSize(DescriptorType.CombinedImageSampler, 4));
        _set = context.AllocateSet(_pool, _setLayout);
        _list = new SceneList(device, resources, [frameSetLayout, resources.Layout, _setLayout],
            new PushConstantRange(SceneDraws.PushStages, 0, (uint)(sizeof(SceneDraws.DrawConstants) + sizeof(ProbeCapturePass.ProbeConstants))));
        _faces = new CubeCapture(resources, _pipelines);

        var description = ProbeCapturePass.CaptureDescription(device.Gpu.Multiview) with
        {
            FragmentShader = "reflection_capture.frag",
            Layout = _list.Layout,
            ColorFormats = [GBuffer.HdrFormat],
        };
        var culled = PipelineFactory.Create(context, description);
        _pipelines.Add(_list.Adopt(
            culled, PipelineFactory.Create(context, description with { TwoSided = true })));
    }

    /// <summary>The cube the capture is drawn into, which the blur reads.</summary>
    public ReflectionCaptureCube Cube { get; }

    /// <summary>World to the sun shadow map round the planned capture, or zero without a sun.</summary>
    public Matrix4x4 SunMatrix => _sun.Matrix;

    /// <summary>
    /// Points the capture at the light probes' atlases and the environment's irradiance, for the soft light, and at its
    /// own sun shadow map through <paramref name="shadowSampler"/>. Call again whenever any is made anew.
    /// </summary>
    public void WriteSet(DescriptorImageInfo irradiance, DescriptorImageInfo depth, DescriptorImageInfo environment, Sampler shadowSampler)
    {
        var sunShadow = new DescriptorImageInfo(shadowSampler, _sun.View, ImageLayout.ShaderReadOnlyOptimal);
        LitCaptureSet.Write(_context, _set, new LitCaptureTextures(irradiance, depth, sunShadow, environment));
    }

    /// <summary>
    /// Plans a capture from <paramref name="probe"/>'s position under <paramref name="view"/>'s sky: picks the draws it
    /// sees, and the sun shadow map round its box for <paramref name="sun"/>, the direction towards the shadow-casting
    /// sun, or null for none. Returns how many instances <see cref="Record"/> will add, so the frame's instance buffer can
    /// be made big enough first.
    /// </summary>
    public int Plan(ReadOnlySpan<DrawItem> draws, in ReflectionProbe probe, in FrameView view, Vector3? sun, long frame)
    {
        _planned = new PlannedCapture(probe.Position, view.Environment.Intensity);
        _kept.Clear();
        _faces.Keep(draws, _scene.Details, probe.Position, Reach, _kept);

        var center = (probe.BoxMin + probe.BoxMax) * 0.5f;
        float radius = MathF.Max(Vector3.Distance(probe.BoxMin, probe.BoxMax) * 0.5f * SunShadowReach, 1f);
        _sun.Plan(sun, center, radius, frame);
        return _kept.Count + (_sun.Redraw ? draws.Length : 0);
    }

    /// <summary>
    /// Records the capture <see cref="Plan"/> planned: the sun's map, the six faces, then the sky and the mips. It leaves
    /// <see cref="ReflectionCaptureCube.CubeView"/> ready for compute shaders to sample.
    /// </summary>
    public void Record(CommandBuffer cmd, DescriptorSet frameSet, ReadOnlySpan<DrawItem> draws, InstanceBuffer instances)
    {
        var scene = new SceneGeometry(draws, _scene.Meshes, _scene.Details, instances);
        _sun.Record(_context.Api, cmd, _scene.Shadows, frameSet, scene);
        Cube.RecordStart(cmd);

        var target = _list.Begin();
        var shot = new CubeShot(_planned.Position, Vector4.Zero, _gpu.Bridge.Adopt(frameSet), _gpu.Bridge.Adopt(_set));
        int[] kept = System.Buffers.ArrayPool<int>.Shared.Rent(Math.Max(_kept.Count, 1));
        _kept.CopyTo(kept);
        _faces.Record(target, Cube.Views, shot, scene, kept.AsSpan(0, _kept.Count));
        System.Buffers.ArrayPool<int>.Shared.Return(kept);
        _list.Play(cmd);

        Cube.RecordFinish(cmd, _planned.EnvironmentIntensity);
    }

    public void Dispose()
    {
        _list.Dispose();
        _context.DestroySets(_pool, _setLayout);
        Cube.Dispose();
        _sun.Dispose();
    }
}
