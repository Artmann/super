using System.Numerics;
using System.Runtime.InteropServices;
using Rendition.Gpu;
using Rendition.Vulkan;

namespace Rendition.Passes;

/// <summary>
/// Draws the scene round a few light probes a frame, each into the six faces of its own slot of
/// <see cref="ProbeVolume.Faces"/>: with multiview a pass a group of slots, each probe drawing its faces
/// <see cref="CubeViews.MultiviewFaces"/> at once into each of its columns, or without, every face of the batch in one pass over <see cref="ProbeFaces.Atlas"/>, through the
/// GPU layer. Each surface is lit as
/// probe_light.glsl says, with the sun, the point and spot lights, the bounce the probes already
/// hold and its own glow, and the alpha keeps its distance from the probe: negative where the probe
/// saw the back of a one-sided surface. Everything is drawn two-sided, so a probe inside a wall can
/// tell. Things too far from a probe to matter are left out on the CPU, and so is anything that
/// moves on its own: ghosts, skinned and swimming things, and glass. Wind is drawn at rest.
/// See "Light probes" in docs/design/probes.md.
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

    private readonly GpuDevice _gpu;
    private readonly LitCaptureGroup _lights;
    private readonly SceneList _list;
    private readonly List<PipelineVariants> _pipelines = [];
    private readonly List<PipelineVariants> _solids = [];
    private readonly CubeCapture _faces;

    // The draws kept for each probe of the batch: _kept[_starts[p] .. _starts[p + 1]).
    private readonly List<int> _kept = [];
    private readonly List<int> _starts = [];
    private readonly List<Vector3> _positions = [];

    // How many triangles the batch draws round its probes, counted once per probe.
    private long _triangles;

    public ProbeCapturePass(
        GpuDevice device, GroupLayoutId frame, ResourceTable resources,
        (SamplerId Linear, SamplerId Shadow) samplers)
    {
        _gpu = device;

        _lights = new LitCaptureGroup(device, samplers, "probeSunShadow", environment: false);
        _list = new SceneList(device, frame, resources, _lights.Layout, CaptureConstantsSize);
        _faces = new CubeCapture(resources, _pipelines, ProbeVolume.FaceSize, _solids);

        _pipelines.Add(CapturePipelines(device, _list, ("probe_capture.frag", ProbeVolume.FacesFormat), cull: false));

        // probe_capture.frag's CUT_OUTS off, for materials without holes.
        _solids.Add(CapturePipelines(device, _list, ("probe_capture.frag", ProbeVolume.FacesFormat), cull: false, overrides: [0u]));
    }

    /// <summary>How many bytes of constants a capture's draws set: the scene's, then the probe's.</summary>
    internal const int CaptureConstantsSize = SceneDraws.ConstantsSize + 16;

    /// <summary>
    /// A capture's pipelines, drawing with <paramref name="fragment"/>'s shader into its format, and with the scene's
    /// position, normal and UV, which is all the capture's vertex shaders read. Where the GPU has multiview, they draw
    /// <see cref="CubeViews.MultiviewFaces"/> faces at once; elsewhere, as on WebGPU, a face a pass, told which by the constants. The fragment shader's
    /// specialization constants are <paramref name="overrides"/>, or its own defaults without them.
    /// </summary>
    internal static PipelineVariants CapturePipelines(
        GpuDevice gpu, SceneList list, (string Shader, GpuFormat Format) fragment, bool cull, uint[]? overrides = null)
    {
        return list.Make(new RenderPipelineDescription
        {
            VertexShader = gpu.CreateShader(gpu.Abilities.Multiview ? "probe_capture.vert" : "probe_capture_face.vert"),
            FragmentShader = gpu.CreateShader(fragment.Shader),
            Targets = [new ColorTargetState(fragment.Format)],
            Vertices = SceneDraws.Reading(0, 1, 3),
            Depth = new DepthState(GpuFormat.Depth32Float, CompareFunction.Greater, Write: true),
            Views = gpu.Abilities.Multiview ? CubeViews.MultiviewFaces : 1,
            Overrides = overrides,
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
    /// The most instanced draws one frame makes round its probes, where a draw into several faces at once with multiview
    /// counts once and one into a single face, without multiview, counts for that face. Each draw costs the CPU, and the GPU a pass's
    /// worth of state: Archer's 32 probes, drawn a face at a time in the browser, made 120,000 draws a frame.
    /// </summary>
    public const int MaxDrawsPerFrame = 6_000;

    /// <summary>
    /// The most triangles, counted once per probe, a batch draws in one pass over <see cref="ProbeFaces.Strip"/>. A
    /// pass a probe costs the GPU about as much as a light probe's draws, but in a shared pass every triangle costs
    /// more: on an M4, a pass a probe took 1.2 ms of Troupe's 1.4 ms of captures, and Reef's 3 million triangles took
    /// 1.4 ms longer in one pass than in 32.
    /// </summary>
    public const long MaxStripTriangles = 1_500_000;

    /// <summary>
    /// Picks the draws each probe of this frame's batch will see, from <paramref name="positions"/>
    /// and each probe's cascade <paramref name="spacings"/>, each model as simple as <paramref name="error"/> pixels of a
    /// face allow (see <see cref="CubeCapture.Gather"/>), taking the probes in order until
    /// <paramref name="maxTriangles"/> or <paramref name="maxDraws"/> is reached. The first probe is always taken.
    /// Returns how many probes it took, and how many instances <see cref="Record"/> will add, so the frame's instance
    /// buffer can be made big enough first.
    /// </summary>
    public (int Probes, int Instances) Prepare(
        ReadOnlySpan<DrawItem> draws, List<PartDetail> details, ReadOnlySpan<Vector3> positions, ReadOnlySpan<float> spacings, float error,
        long maxTriangles = MaxTrianglesPerFrame, int maxDraws = MaxDrawsPerFrame)
    {
        int drawsPerBatch = _gpu.Abilities.Multiview ? 6 / CubeViews.MultiviewFaces : 6;
        _kept.Clear();
        _starts.Clear();
        _positions.Clear();
        long triangles = 0;
        long drawCount = 0;
        if (positions.Length > 0)
        {
            _faces.Gather(draws, details, error);
        }

        for (int p = 0; p < positions.Length; p++)
        {
            int start = _kept.Count;
            long probeTriangles = _faces.Keep(positions[p], spacings[p] * ReachSpacings, _kept);
            long probeDraws = (long)_faces.Batches(CollectionsMarshal.AsSpan(_kept)[start..]) * drawsPerBatch;
            if (p > 0 && (triangles + probeTriangles > maxTriangles || drawCount + probeDraws > maxDraws))
            {
                _kept.RemoveRange(start, _kept.Count - start);
                break;
            }

            triangles += probeTriangles;
            drawCount += probeDraws;
            _starts.Add(start);
            _positions.Add(positions[p]);
        }

        _starts.Add(_kept.Count);
        _triangles = triangles;
        return (_positions.Count, _kept.Count);
    }

    /// <summary>
    /// Draws each probe <see cref="Prepare"/> picked into the slot of the same index in
    /// <paramref name="volume"/>'s faces, and leaves the faces ready for
    /// <see cref="ProbeVolume.RecordFold(Gpu.CommandList, ValueTuple{int, int}, float, float, bool)"/>. Returns whether it drew them
    /// into the faces' <see cref="ProbeFaces.Strip"/>, for the fold to read them from there.
    /// </summary>
    public bool Record(CommandList list, ProbeVolume volume, BindGroupId frameSet, in SceneGeometry scene)
    {
        int probes = _positions.Count;
        if (probes == 0)
        {
            return false;
        }

        // A light batch with multiview goes into one pass over the strip, a column a probe, and a heavy one a pass a
        // probe into its own layers. Without multiview every face goes into one pass over the atlas, a row a probe, and
        // is copied into its layer after.
        var faces = volume.Faces!;
        var start = new CubeShot(default, new Vector4(0f, 0f, 0f, ProbeVolume.SkyMark), frameSet, _lights.Id);
        var shared = faces.Atlas is { } atlas ? (atlas.ColorView, atlas.DepthView)
            : _triangles <= MaxStripTriangles && faces.Strip is { } strip ? (strip.ColorView, strip.DepthView)
            : ((ViewId Color, ViewId Depth)?)null;
        if (shared is { } views)
        {
            Begin(list, views.Color, views.Depth, start);
        }

        DrawProbes(list, faces, start, scene, shared is not null);
        if (shared is null)
        {
            return false;
        }

        list.EndPass();
        if (faces.Atlas is null)
        {
            return true;
        }

        faces.CopyFromAtlas(list, probes);
        return false;
    }

    // Draws each probe of the batch from the start's frame: into its row of the atlas or its column of the strip, in the
    // pass begun over the one that's shared, or else a pass a probe into the probe's own six layers.
    private void DrawProbes(CommandList list, ProbeFaces faces, in CubeShot start, in SceneGeometry scene, bool shared)
    {
        var target = _list.Begin(list);
        int[] order = System.Buffers.ArrayPool<int>.Shared.Rent(Math.Max(_kept.Count, 1));
        for (int p = 0; p < _positions.Count; p++)
        {
            var kept = KeptBy(p, order);
            var shot = start with { Position = _positions[p] };
            if (!shared)
            {
                _faces.Record(target, faces.Views(p), shot, scene, kept);
            }
            else if (faces.Atlas is not null)
            {
                _faces.RecordFaces(target, shot, scene, kept, p);
            }
            else
            {
                _faces.RecordColumns(target, shot, scene, kept, p);
            }
        }

        System.Buffers.ArrayPool<int>.Shared.Return(order);
    }

    // Begins a pass that faces are drawn in, clearing the depth to the reversed-Z far plane.
    private void Begin(CommandList list, ViewId color, ViewId depth, in CubeShot shot)
    {
        list.BeginRenderPass([new ColorTarget(color, LoadOp.Clear, shot.Clear)], new DepthTarget(depth, LoadOp.Clear, 0f, ReadOnly: false));
        _faces.Start(list, shot);
    }

    // Copies the draws Prepare kept for probe p into the front of order, which the capture may reorder.
    private Span<int> KeptBy(int probe, int[] order)
    {
        int start = _starts[probe];
        var kept = order.AsSpan(0, _starts[probe + 1] - start);
        for (int i = 0; i < kept.Length; i++)
        {
            kept[i] = _kept[start + i];
        }

        return kept;
    }

    public void Dispose()
    {
        _list.Dispose();
        _lights.Dispose();
    }
}
