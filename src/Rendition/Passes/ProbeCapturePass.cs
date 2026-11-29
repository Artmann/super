using System.Numerics;
using System.Runtime.InteropServices;
using Silk.NET.Vulkan;
using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Rendition.Vulkan;

namespace Rendition.Passes;

/// <summary>
/// Draws the scene round a few light probes a frame, each into the six faces of its own slot of
/// <see cref="ProbeVolume.Faces"/>, in one multiview pass or a pass a face, through the GPU layer. Each surface is lit as
/// probe_light.glsl says, with the sun, the point and spot lights, the bounce the probes already
/// hold and its own glow, and the alpha keeps its distance from the probe: negative where the probe
/// saw the back of a one-sided surface. Everything is drawn two-sided, so a probe inside a wall can
/// tell. Things too far from a probe to matter are left out on the CPU, and so is anything that
/// moves on its own: ghosts, skinned and swimming things, and glass. Wind is drawn at rest.
/// See "Light probes" in docs/design.md.
/// </summary>
internal sealed unsafe class ProbeCapturePass : IDisposable
{
    /// <summary>How far, in the probe's cascade spacings, a draw can be and still be drawn round it.</summary>
    public const float ReachSpacings = 16f;

    // Must match the push block in probe_capture.vert, probe_capture.frag and reflection_capture.frag.
    [StructLayout(LayoutKind.Sequential)]
    internal struct ProbeConstants
    {
        public Vector4 Probe;
    }

    private readonly VulkanGpu _gpu;
    private readonly LitCaptureGroup _lights;
    private readonly SceneList _list;
    private readonly List<PipelineVariants> _pipelines = [];
    private readonly CubeCapture _faces;

    // The draws kept for each probe of the batch: _kept[_starts[p] .. _starts[p + 1]).
    private readonly List<int> _kept = [];
    private readonly List<int> _starts = [];
    private readonly List<Vector3> _positions = [];

    public ProbeCapturePass(
        (VulkanContext Context, VulkanGpu Gpu) device, GroupLayoutId frame, ResourceTable resources,
        (SamplerId Linear, SamplerId Shadow) samplers)
    {
        _gpu = device.Gpu;

        _lights = new LitCaptureGroup(device.Gpu, samplers, "probeSunShadow", environment: false);
        _list = new SceneList(device, frame, resources, _lights.Layout, CaptureConstantsSize);
        _faces = new CubeCapture(resources, _pipelines);

        _pipelines.Add(CapturePipelines(device.Gpu, _list, ("probe_capture.frag", ProbeVolume.FacesFormat), cull: false));
    }

    /// <summary>How many bytes of constants a capture's draws set: the scene's, then the probe's.</summary>
    internal const int CaptureConstantsSize = SceneDraws.ConstantsSize + 16;

    /// <summary>
    /// A capture's pipelines, drawing with <paramref name="fragment"/>'s shader into its format, and with the scene's
    /// position, normal and UV, which is all the capture's vertex shaders read. Where the GPU can, they draw the six
    /// faces at once; that is built by hand and adopted, since the layer, like WebGPU, has no multiview. Elsewhere a
    /// face a pass, told which by the constants, made by the layer.
    /// </summary>
    internal static PipelineVariants CapturePipelines(
        VulkanGpu gpu, SceneList list, (string Shader, GpuFormat Format) fragment, bool cull)
    {
        if (gpu.Multiview)
        {
            return list.Adopt(new PipelineDescription
            {
                VertexShader = "probe_capture.vert",
                FragmentShader = fragment.Shader,
                ColorFormats = [VulkanFormats.Of(fragment.Format)],
                DepthFormat = VulkanFormats.Of(GBuffer.DepthFormat),
                VertexBindings = SceneDraws.VertexBindings,
                VertexAttributes = [SceneDraws.VertexAttributes[0], SceneDraws.VertexAttributes[1], SceneDraws.VertexAttributes[3]],
                ViewMask = 0x3Fu,
            }, cull);
        }

        return list.Make(new RenderPipelineDescription
        {
            VertexShader = gpu.CreateShader("probe_capture_face.vert"),
            FragmentShader = gpu.CreateShader(fragment.Shader),
            Targets = [new ColorTargetState(fragment.Format)],
            Vertices = SceneDraws.Reading(0, 1, 3),
            Depth = new DepthState(GpuFormat.Depth32Float, CompareFunction.Greater, Write: true),
        }, cull);
    }

    /// <summary>
    /// Points the capture at the probes' atlases, for the bounce, and at the probes' sun shadow map.
    /// Call again, while the GPU is idle, whenever either is made anew.
    /// </summary>
    public void WriteSet(ViewId irradiance, ViewId depth, ViewId sunShadow) =>
        _lights.Write(new LitCaptureTextures(irradiance, depth, sunShadow));

    /// <summary>
    /// Whether a draw belongs in a probe's view at all: not a ghost, nothing skinned or swimming,
    /// nothing see-through, and something to draw.
    /// </summary>
    public static bool Captures(in DrawItem draw, MaterialFlags flags) =>
        draw.Ghost is null
        && draw.Bones.Count == 0
        && draw.Swim.Amplitude == 0f
        && draw.IndexCount != 0
        && (flags & MaterialFlags.Transparent) == 0;

    /// <summary>
    /// The most triangles one frame draws round its probes, counted once per probe rather than per
    /// face. Past it the rest of the batch waits for a later frame, so a dense scene updates fewer
    /// probes a frame instead of stalling the GPU: 32 probes round Courtyard's 830,000 triangles
    /// lost the device.
    /// </summary>
    public const long MaxTrianglesPerFrame = 8_000_000;

    /// <summary>
    /// Picks the draws each probe of this frame's batch will see, from <paramref name="positions"/>
    /// and each probe's cascade <paramref name="spacings"/>, taking the probes in order until
    /// <paramref name="maxTriangles"/> is reached. The first probe is always taken. Returns how many
    /// probes it took, and how many instances <see cref="Record"/> will add, so the frame's instance
    /// buffer can be made big enough first.
    /// </summary>
    public (int Probes, int Instances) Prepare(
        ReadOnlySpan<DrawItem> draws, List<PartDetail> details, ReadOnlySpan<Vector3> positions, ReadOnlySpan<float> spacings,
        long maxTriangles = MaxTrianglesPerFrame)
    {
        _kept.Clear();
        _starts.Clear();
        _positions.Clear();
        long triangles = 0;
        for (int p = 0; p < positions.Length; p++)
        {
            int start = _kept.Count;
            long probeTriangles = _faces.Keep(draws, details, positions[p], spacings[p] * ReachSpacings, _kept);
            if (p > 0 && triangles + probeTriangles > maxTriangles)
            {
                _kept.RemoveRange(start, _kept.Count - start);
                break;
            }

            triangles += probeTriangles;
            _starts.Add(start);
            _positions.Add(positions[p]);
        }

        _starts.Add(_kept.Count);
        return (_positions.Count, _kept.Count);
    }

    /// <summary>
    /// Draws each probe <see cref="Prepare"/> picked into the slot of the same index in
    /// <paramref name="volume"/>'s faces, and leaves the faces ready for <see cref="ProbeVolume.RecordFold(Gpu.CommandList, int, float, float)"/>.
    /// </summary>
    public void Record(CommandList list, ProbeVolume volume, DescriptorSet frameSet, in SceneGeometry scene)
    {
        int probes = _positions.Count;
        if (probes == 0)
        {
            return;
        }

        var (frame, lights) = (_gpu.Bridge.Adopt(frameSet), _lights.Id);
        var target = _list.Begin(list);
        int[] order = System.Buffers.ArrayPool<int>.Shared.Rent(Math.Max(_kept.Count, 1));
        for (int p = 0; p < probes; p++)
        {
            int start = _starts[p];
            int count = _starts[p + 1] - start;
            var kept = order.AsSpan(0, count);
            for (int i = 0; i < count; i++)
            {
                kept[i] = _kept[start + i];
            }

            var shot = new CubeShot(_positions[p], new Vector4(0f, 0f, 0f, ProbeVolume.SkyMark), frame, lights);
            _faces.Record(target, volume.Faces!.Views(p), shot, scene, kept);
        }

        System.Buffers.ArrayPool<int>.Shared.Return(order);
    }

    public void Dispose()
    {
        _list.Dispose();
        _lights.Dispose();
    }
}
