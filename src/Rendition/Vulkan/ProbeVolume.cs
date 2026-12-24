using Rendition.Gpu;
using Rendition.Passes;

namespace Rendition.Vulkan;

/// <summary>
/// The light probes' data on the GPU. Each probe has a tile in two atlases: the light reaching
/// it from every direction, and the mean and mean square of the distance it sees in every
/// direction, which lets a surface tell whether a probe is behind a wall from it. Each atlas is a
/// 2D array of five layers: the four cascades that follow the camera, finest first, then the fixed
/// grid in <see cref="FixedGridLayer"/>. A frame's probe update draws each probe's six faces into
/// its slot of the <see cref="Faces"/>, <see cref="RecordFold(Gpu.CommandList, int, int, float, float)"/> folds them into a staging slot of the
/// <see cref="Atlases"/>, and <see cref="RecordBlend(Gpu.CommandList, int, IReadOnlyList{ProbeId}, float, float)"/> blends a batch of slots into the atlases.
///
/// Nothing real is made until <see cref="EnsureStorage"/>: until then the atlases are a one-tile
/// stand-in, so a renderer with the probes switched off holds almost nothing.
/// See "Light probes" in docs/design/probes.md.
/// </summary>
internal sealed class ProbeVolume : IDisposable
{
    /// <summary>How many texels across each captured face is. The probes keep only soft light, so this is plenty.</summary>
    public const uint FaceSize = ProbeFaces.FaceSize;

    /// <summary>
    /// What a face's alpha holds where nothing was drawn: further than any probe looks. Must match
    /// SKY_MARK in probe_fold.comp.
    /// </summary>
    public const float SkyMark = 1e4f;

    /// <summary>Texels across a tile, without its border. Must match probes.glsl and probe_fold.glsl.</summary>
    public const int IrradianceTexels = ProbeVolumeAtlases.IrradianceTexels;
    public const int DepthTexels = ProbeVolumeAtlases.DepthTexels;

    /// <summary>The atlas layer of the fixed grid. Layers 0 to 3 are the cascades.</summary>
    public const int FixedGridLayer = ProbeVolumeAtlases.FixedGridLayer;

    /// <summary>The atlases' layers: four cascades and the fixed grid.</summary>
    public const int Layers = ProbeVolumeAtlases.Layers;

    /// <summary>One probe's two bordered tiles in the staging buffer. See <see cref="ProbeVolumeAtlases.StagedTileBytes"/>.</summary>
    public const int StagedTileBytes = ProbeVolumeAtlases.StagedTileBytes;

    /// <summary>The faces' colour: the light seen in rgb and the distance in alpha.</summary>
    public const GpuFormat FacesFormat = ProbeFaces.ColorFormat;

    private readonly GpuDevice _device;
    private readonly ProbeVolumePasses _passes;

    /// <summary>
    /// Whether this GPU can update the probes: whether a compute shader can read and write the depth atlas's two half
    /// floats, as <see cref="GpuAbilities.HalfFloatPairs"/> says. Without it the atlases are still bound, but nothing is
    /// captured and surfaces use the sky.
    /// </summary>
    public readonly bool Supported;

    /// <summary>
    /// Makes the stand-in atlases. <paramref name="sky"/> is the sharp sky, which the fold reads where
    /// a probe saw nothing.
    /// </summary>
    public ProbeVolume(GpuDevice device, ViewId sky)
    {
        _device = device;
        Supported = device.Abilities.HalfFloatPairs is not null;
        _passes = new ProbeVolumePasses(device, sky, Supported);
        Atlases = Placeholder();
    }

    /// <summary>
    /// The atlases, the staging slots the folds write and the ids the blend reads. One tile per layer and one
    /// staging slot until <see cref="EnsureStorage"/> makes the real ones.
    /// </summary>
    public ProbeVolumeAtlases Atlases { get; private set; }

    /// <summary>The faces a batch of probes is drawn into. Null until <see cref="EnsureStorage"/> makes them.</summary>
    public ProbeFaces? Faces { get; private set; }

    /// <summary>The device it was made on, for <see cref="ProbeVolumeTraces"/>.</summary>
    public GpuDevice Device => _device;

    /// <summary>An empty command list to record a fold or blend onto outside a frame.</summary>
    public CommandList Scratch() => _passes.Scratch();

    /// <summary>Whether the real atlases and faces exist, rather than the stand-in.</summary>
    public bool Allocated => Faces is not null;

    /// <summary>The quality the storage was made for. Only meaningful while <see cref="Allocated"/>.</summary>
    public ProbeQuality Quality { get; private set; }

    /// <summary>
    /// How far a rasterized update moves a probe already captured towards its new light, and how many updates a near one
    /// gets after a change before the probes are settled. Halfway and one, so its light settles over a few updates
    /// instead of flickering and later refreshes finish the change, unless <see cref="RendererCatchUp.DrawOnDemand"/>
    /// says none will come. A first capture is taken whole.
    /// </summary>
    public (float Share, int PerChange) RasterUpdate { get; set; } = (0.5f, 1);

    /// <summary>
    /// Makes the atlases, faces and staging for a quality, if they aren't already, with every probe
    /// uncaptured. Waits for the device when it makes them, so it is for the first frame with the
    /// probes on and for a change of quality, never every frame. Returns true when the views changed,
    /// so the caller must write its descriptors again.
    /// </summary>
    public bool EnsureStorage(ProbeQuality quality)
    {
        if (Allocated && quality == Quality)
        {
            return false;
        }

        _device.Queue.WaitIdle();
        DestroyStorage();
        Quality = quality;
        var budget = ProbeBudget.For(quality);
        Atlases = new ProbeVolumeAtlases(_device, ProbeVolumeAtlases.Grid(quality), budget.Traced, Supported);
        Faces = new ProbeFaces(_device, budget.Raster);
        if (Supported)
        {
            _passes.PointAt(Atlases, Faces.ArrayView, Faces.Strip?.ArrayView);
        }

        return true;
    }

    /// <summary>
    /// Frees the atlases and faces and puts the stand-in back, for when the probes are switched off.
    /// Waits for the device. Returns true when there was anything to free, so the caller must write
    /// its descriptors again.
    /// </summary>
    public bool Release()
    {
        if (!Allocated)
        {
            return false;
        }

        _device.Queue.WaitIdle();
        DestroyStorage();
        Atlases = Placeholder();
        return true;
    }

    /// <summary>
    /// Folds the six faces of each of <paramref name="count"/> slots of the <see cref="Faces"/> from
    /// <paramref name="firstSlot"/> into the same staging slots, side by side in one dispatch.
    /// <paramref name="spacing"/> is the probes' cascade's: further than two spacings a probe lights
    /// nothing, so distances stop there. Where it saw nothing it sees the sky: the environment times
    /// <paramref name="environmentIntensity"/>, whether or
    /// not the view shows the environment there, so a probe in the open reads as no probe does.
    /// </summary>
    public void RecordFold(CommandList list, int firstSlot, int count, float spacing, float environmentIntensity) =>
        RecordFold(list, (firstSlot, count), spacing, environmentIntensity, strip: false);

    /// <summary>
    /// Folds the <paramref name="slots"/> as <see cref="RecordFold(CommandList, int, int, float, float)"/> does, from the
    /// faces' <see cref="ProbeFaces.Strip"/> where <paramref name="strip"/> says the batch was drawn there.
    /// </summary>
    public void RecordFold(CommandList list, (int First, int Count) slots, float spacing, float environmentIntensity, bool strip)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(slots.First);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(slots.Count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(slots.First + slots.Count, Math.Min(Atlases.StagingSlots, Faces?.Slots ?? 0));
        if (strip && Faces?.Strip is null)
        {
            throw new InvalidOperationException("The faces have no strip to fold from, as the device has no multiview.");
        }

        _passes.RecordFold(list, slots, spacing * 2f, environmentIntensity, strip);
    }

    /// <summary>
    /// Makes uncaptured every probe of one atlas layer whose cell lies in the slab <paramref name="cells"/> names.
    /// The cells wrap to their slots as <see cref="ProbeCascades.Slot"/> does.
    /// </summary>
    public void RecordInvalidate(CommandList list, in ProbeInvalidation cells)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cells.Layer);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(cells.Layer, Layers);
        int total = cells.Counts.X * cells.Counts.Y * cells.Counts.Z;
        ArgumentOutOfRangeException.ThrowIfGreaterThan(total, Atlases.Columns * Atlases.Rows);
        _passes.RecordInvalidate(list, cells, total);
    }

    /// <summary>
    /// Blends staging slots 0 to batch.Count - 1 into the probes the batch names, in the same
    /// order: a probe never captured takes its new tile whole, and one already captured moves
    /// <paramref name="alpha"/> of the way towards it. With <paramref name="snap"/> above 0, a probe whose
    /// mean light changed by more moves further, all the way once the change is <paramref name="snap"/> of its
    /// light. Surfaces lit from the probes in this same command buffer, and in later ones, wait for it. The ids go in
    /// <paramref name="frame"/>'s buffer: the ring slot of the frame being recorded. Allocates nothing.
    /// </summary>
    public void RecordBlend(CommandList list, int frame, IReadOnlyList<ProbeId> batch, float alpha, float snap = 0f)
    {
        // The layer waits for the ids, the folds or copies that filled the staging slots and anything still reading
        // the atlases, and the draws that read them after wait for the blend.
        if (Atlases.WriteIds(frame, batch))
        {
            _passes.RecordBlend(list, frame, batch.Count, alpha, snap);
        }
    }

    /// <summary>
    /// Writes <paramref name="tiles"/> into the first staging slots, <see cref="StagedTileBytes"/> each, and blends them
    /// as the frame does but now, for the probe test hooks. The GPU must have finished every frame. Waits for the GPU.
    /// </summary>
    public void Blend(ReadOnlySpan<byte> tiles, IReadOnlyList<ProbeId> batch, float alpha)
    {
        if (Atlases.WriteIds(0, batch))
        {
            _device.WriteBuffer(Atlases.Staging, 0, tiles);
            int count = batch.Count;
            _device.Queue.SubmitNow(list => _passes.RecordBlend(list, 0, count, alpha, 0f));
        }
    }

    public void Dispose()
    {
        DestroyStorage();
        _passes.Dispose();
    }

    // One tile per layer and one staging slot: enough to bind, and to keep the test hooks working.
    private ProbeVolumeAtlases Placeholder() => new(_device, (1, 1), 1, Supported);

    private void DestroyStorage()
    {
        Atlases.Dispose();
        Faces?.Dispose();
        Faces = null;
    }
}
