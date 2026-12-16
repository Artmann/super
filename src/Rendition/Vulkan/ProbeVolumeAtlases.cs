using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Rendition.Passes;

namespace Rendition.Vulkan;

/// <summary>
/// The light probes' two atlases, the light each probe sees and the distances it sees, five layers each, with the
/// staging slots the folds write tiles into and the ids buffer that names each slot's probe for the blend. Both
/// atlases stay in the general layout for good, so the blend writes them and lighting samples them. They're cleared by
/// writing zeros into every layer, since WebGPU has no way to clear a texture outside a render pass.
/// </summary>
internal sealed class ProbeVolumeAtlases : IDisposable
{
    /// <summary>Texels across a tile, without its border. Must match probes.glsl and probe_fold.glsl.</summary>
    public const int IrradianceTexels = 8;
    public const int DepthTexels = 16;

    /// <summary>The atlas layer of the fixed grid. Layers 0 to 3 are the cascades.</summary>
    public const int FixedGridLayer = ProbeScheduler.FixedGrid;

    /// <summary>The atlases' layers: four cascades and the fixed grid.</summary>
    public const int Layers = FixedGridLayer + 1;

    /// <summary>
    /// One probe's two bordered tiles in the staging buffer: 10 × 10 RGBA floats and 18 × 18 RG
    /// floats. Must match StagedTile in Shaders/probe_fold.glsl.
    /// </summary>
    public const int StagedTileBytes = (IrradianceTexels + 2) * (IrradianceTexels + 2) * 16 + (DepthTexels + 2) * (DepthTexels + 2) * 8;

    private readonly GpuDevice _gpu;
    // Each atlas with the bytes one of its layers takes.
    private readonly ((TextureId Id, int LayerBytes) Irradiance, (TextureId Id, int LayerBytes) Depth) _atlases;
    private readonly int[] _ids;

    /// <summary>
    /// Makes atlases of <paramref name="grid"/> tiles in each layer, all cleared, with <paramref name="stagingSlots"/>
    /// staging slots. With <paramref name="storage"/> compute shaders can write them. Waits for the GPU.
    /// </summary>
    public ProbeVolumeAtlases(GpuDevice gpu, (int Columns, int Rows) grid, int stagingSlots, bool storage)
    {
        _gpu = gpu;
        (Columns, Rows) = grid;
        StagingSlots = stagingSlots;
        _ids = new int[stagingSlots * 2];
        const int irradianceTile = IrradianceTexels + 2;
        const int depthTile = DepthTexels + 2;
        (var irradiance, IrradianceView) = CreateAtlas(Columns * irradianceTile, Rows * irradianceTile, GpuFormat.Rgba16Float, storage);
        // Two half floats a texel, in four on WebGPU, which writes no two-channel half floats without texture-formats-tier1.
        (var depth, DepthView) = CreateAtlas(Columns * depthTile, Rows * depthTile, gpu.Abilities.HalfFloatPairs ?? GpuFormat.Rg16Float, storage);
        _atlases = (irradiance, depth);
        Staging = gpu.CreateBuffer(new BufferDescription((long)stagingSlots * StagedTileBytes,
            BufferUsage.Storage | BufferUsage.CopySource | BufferUsage.CopyDestination));
        Ids = new FrameBuffers(gpu, FrameRing.Count, (long)stagingSlots * 8, BufferUsage.Storage);
        Clear();
    }

    /// <summary>Tiles across each atlas layer.</summary>
    public int Columns { get; }

    /// <summary>Tile rows in each atlas layer.</summary>
    public int Rows { get; }

    /// <summary>The most probes one blend takes.</summary>
    public int StagingSlots { get; }

    public ViewId IrradianceView { get; }

    public ViewId DepthView { get; }

    /// <summary>Folded tiles waiting to be blended into the atlases, <see cref="StagedTileBytes"/> each.</summary>
    public BufferId Staging { get; }

    /// <summary>
    /// Two ints a staging slot: the layer and the slot of the probe it blends into, in a buffer for each frame in flight,
    /// so a frame writes its batch in place while the GPU may still blend the one before.
    /// </summary>
    public FrameBuffers Ids { get; }

    /// <summary>
    /// Whether any cascade tile has been written since the atlases were last cleared. Until one is,
    /// surfaces skip the cascades.
    /// </summary>
    public bool CascadesWritten { get; private set; }

    /// <summary>Enough tiles for a cascade or the fixed grid, laid out near square.</summary>
    public static (int Columns, int Rows) Grid(ProbeQuality quality)
    {
        int tiles = Math.Max(ProbeCascades.Layouts(quality)[0].Total, ProbeGrid.MaxProbes);
        int columns = (int)Math.Ceiling(Math.Sqrt(tiles));
        int rows = (tiles + columns - 1) / columns;
        return (columns, rows);
    }

    /// <summary>Clears every layer of both atlases, so every probe is uncaptured again. Waits for the GPU.</summary>
    public void Clear()
    {
        ClearAtlas(_atlases.Irradiance);
        ClearAtlas(_atlases.Depth);
        _gpu.Queue.Flush();
        CascadesWritten = false;
    }

    /// <summary>
    /// Writes each probe's layer and slot into frame <paramref name="frame"/>'s <see cref="Ids"/>, two ints a probe, for
    /// the blend to read, and notes when a cascade is written. Returns false for an empty batch,
    /// which writes and blends nothing.
    /// </summary>
    public bool WriteIds(int frame, IReadOnlyList<ProbeId> batch)
    {
        ArgumentNullException.ThrowIfNull(batch);
        if (batch.Count == 0)
        {
            return false;
        }

        ArgumentOutOfRangeException.ThrowIfGreaterThan(batch.Count, StagingSlots);
        PackIds(batch);
        Ids.Write(frame, _ids.AsSpan(0, batch.Count * 2));
        return true;
    }

    private void PackIds(IReadOnlyList<ProbeId> batch)
    {
        for (int i = 0; i < batch.Count; i++)
        {
            var id = batch[i];
            if (id.Cascade < 0 || id.Cascade >= Layers || id.Slot < 0 || id.Slot >= Columns * Rows)
            {
                throw new ArgumentOutOfRangeException(nameof(batch), id, "There is no such probe in the atlases.");
            }

            _ids[i * 2] = id.Cascade;
            _ids[i * 2 + 1] = id.Slot;
            if (id.Cascade < FixedGridLayer)
            {
                CascadesWritten = true;
            }
        }
    }

    public void Dispose()
    {
        _gpu.Destroy(_atlases.Irradiance.Id);
        _gpu.Destroy(_atlases.Depth.Id);
        _gpu.Destroy(Staging);
        Ids.Dispose();
    }

    // A five-layer atlas. Without storage it still rests in General, where the blend and lighting expect it.
    private ((TextureId Id, int LayerBytes) Atlas, ViewId View) CreateAtlas(int width, int height, GpuFormat format, bool storage)
    {
        var description = new TextureDescription(width, height, format,
            TextureUsage.CopySource | TextureUsage.CopyDestination | (storage ? TextureUsage.Storage : 0)) { Layers = Layers };
        var id = _gpu.CreateTexture(description with { Stored = !storage });
        return ((id, GpuFormats.Size(format, width, height)), _gpu.CreateView(id, default));
    }

    // Zeros into every layer: black, and every probe uncaptured.
    private void ClearAtlas((TextureId Id, int LayerBytes) atlas)
    {
        var zeros = new byte[atlas.LayerBytes];
        for (int layer = 0; layer < Layers; layer++)
        {
            _gpu.WriteTexture(atlas.Id, new TextureWrite(Layer: layer), zeros);
        }
    }
}
