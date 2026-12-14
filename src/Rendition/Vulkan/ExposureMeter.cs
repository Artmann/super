using Rendition.Gpu;
using Rendition.Passes;

namespace Rendition.Vulkan;

/// <summary>
/// Meters the lit frame for auto exposure, all on the GPU: exposure_histogram.comp counts its
/// pixels by brightness, then exposure_adapt.comp moves the exposure it keeps in a small buffer
/// towards the middle of them, and the tonemap reads that buffer. Nothing comes back to the CPU,
/// which only says how far the exposure may move each frame. See "Post-processing" in docs/design/post-processing.md.
/// </summary>
internal sealed unsafe class ExposureMeter : IDisposable
{
    /// <summary>The bins, then the adapted EV and a pad. Must match ExposureState in exposure.glsl.</summary>
    private const ulong StateSize = (Exposure.Bins + 2) * sizeof(uint);

    private const int GroupSize = 16;

    /// <summary>Must match Metering in exposure.glsl. Both passes push the same.</summary>
    private struct MeteringConstants
    {
        public float Rise;
        public float Fall;
        public float Darkest;
        public float Brightest;
        public float Centre;
        public int Snap;
    }

    private readonly GpuDevice _gpu;
    private readonly BufferId _state;
    private readonly ImageGroup _group;
    private readonly ComputePass _histogram;
    private readonly ComputePass _adapt;
    private GpuExtent _sourceSize;

    /// <summary>A meter sampling the frame through <paramref name="sampler"/>.</summary>
    public ExposureMeter(GpuDevice gpu, SamplerId sampler)
    {
        _gpu = gpu;
        _state = gpu.CreateBuffer(new BufferDescription((long)StateSize, BufferUsage.Storage | BufferUsage.CopyDestination | BufferUsage.CopySource));
        Layout = gpu.CreateGroupLayout(
        [
            new GroupEntry("exposure", 0, ResourceKind.StorageBuffer, ShaderStages.Compute | ShaderStages.Fragment),
            new GroupEntry("hdrTexture", 1, ResourceKind.ImageWithSampler, ShaderStages.Compute),
        ]);
        _group = new ImageGroup(gpu, sampler);
        _histogram = new ComputePass(gpu, "exposure_histogram.comp", [Layout]);
        _adapt = new ComputePass(gpu, "exposure_adapt.comp", [Layout]);

        // Empty bins and an exposure of 0 EV, before the first frame meters. That frame snaps, so the 0 is never seen.
        gpu.WriteBuffer(_state, 0, new byte[StateSize]);
    }

    /// <summary>The state buffer at binding 0, for the compute passes, the tonemap and FSR, and the frame at binding 1.</summary>
    public GroupLayoutId Layout { get; }

    /// <summary>The group the tonemap and FSR set to read the adapted exposure, once <see cref="SetSource"/> has run.</summary>
    public BindGroupId Group => _group.Id;

    /// <summary>
    /// Points the histogram at the frame it meters: the lit picture before bloom. Only call it while
    /// no frame in flight uses the group.
    /// </summary>
    public void SetSource(ViewId source, GpuExtent size)
    {
        _sourceSize = size;
        _group.Make(Layout, [("hdrTexture", source)], [("exposure", _state)]);
    }

    /// <summary>
    /// Copies the exposure <paramref name="from"/> has adapted to, so this meter starts from it. Recorded ahead of
    /// <see cref="Record"/>, with the meter's step not snapping.
    /// </summary>
    public void CopyExposureFrom(CommandList list, ExposureMeter from) =>
        list.Copy(from._state, Exposure.Bins * sizeof(uint), _state, Exposure.Bins * sizeof(uint), sizeof(float));

    /// <summary>
    /// Counts this frame's pixels and moves the exposure by <paramref name="step"/>, before the tonemap reads it. Each
    /// dispatch is a compute pass, which sees what was drawn and dispatched before it, so the meter places no barriers.
    /// </summary>
    public void Record(CommandList list, ExposureStep step)
    {
        var aim = step.Aim;
        var constants = new MeteringConstants
        {
            Rise = step.Rise,
            Fall = step.Fall,
            Darkest = aim.Darkest,
            Brightest = aim.Brightest,
            Centre = aim.Centre,
            Snap = step.Snap ? 1 : 0,
        };
        var bytes = new ReadOnlySpan<byte>(&constants, sizeof(MeteringConstants));
        var groups = (((int)_sourceSize.Width + GroupSize - 1) / GroupSize, ((int)_sourceSize.Height + GroupSize - 1) / GroupSize, 1);

        _histogram.Record(list, [Group], bytes, groups);
        _adapt.Record(list, [Group], bytes, (1, 1, 1));
    }

    public void Dispose()
    {
        _histogram.Dispose();
        _adapt.Dispose();
        _group.Dispose();
        _gpu.Destroy(Layout);
        _gpu.Destroy(_state);
    }
}
