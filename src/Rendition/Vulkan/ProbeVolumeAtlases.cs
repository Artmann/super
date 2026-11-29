using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Rendition.Passes;
using Silk.NET.Vulkan;

namespace Rendition.Vulkan;

/// <summary>
/// The light probes' two atlases, the light each probe sees and the distances it sees, five layers each, with the
/// staging slots the folds write tiles into and the ids buffer that names each slot's probe for the blend. Both
/// atlases stay in the general layout for good, so the blend writes them and lighting samples them.
/// </summary>
internal sealed unsafe class ProbeVolumeAtlases : IDisposable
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


    /// <summary>Everything that reads or writes the atlases after a pass changes them: lighting, the blend and the next clear.</summary>
    public static readonly (PipelineStageFlags2 Stage, AccessFlags2 Access) Readers = (
        PipelineStageFlags2.FragmentShaderBit | PipelineStageFlags2.ComputeShaderBit,
        AccessFlags2.ShaderSampledReadBit | AccessFlags2.ShaderStorageReadBit | AccessFlags2.ShaderStorageWriteBit);

    private readonly VulkanContext _context;
    private readonly VulkanGpu _gpu;
    private readonly (TextureId Id, Image Image) _irradiance;
    private readonly (TextureId Id, Image Image) _depth;

    /// <summary>
    /// Makes atlases of <paramref name="grid"/> tiles in each layer, all cleared, with <paramref name="stagingSlots"/>
    /// staging slots. With <paramref name="storage"/> compute shaders can write them. Waits for the GPU.
    /// </summary>
    public ProbeVolumeAtlases((VulkanContext Context, VulkanGpu Gpu) device, (int Columns, int Rows) grid, int stagingSlots, bool storage)
    {
        var context = device.Context;
        (_context, _gpu) = device;
        (Columns, Rows) = grid;
        StagingSlots = stagingSlots;
        const int irradianceTile = IrradianceTexels + 2;
        const int depthTile = DepthTexels + 2;
        (_irradiance, IrradianceView) = CreateAtlas(Columns * irradianceTile, Rows * irradianceTile, GpuFormat.Rgba16Float, storage);
        (_depth, DepthView) = CreateAtlas(Columns * depthTile, Rows * depthTile, GpuFormat.Rg16Float, storage);
        Staging = new GpuBuffer(context, (ulong)stagingSlots * StagedTileBytes,
            BufferUsageFlags.TransferSrcBit |
            BufferUsageFlags.StorageBufferBit | BufferUsageFlags.TransferDstBit, MemoryPropertyFlags.DeviceLocalBit);
        Ids = new GpuBuffer(context, (ulong)stagingSlots * 8,
            BufferUsageFlags.StorageBufferBit | BufferUsageFlags.TransferDstBit, MemoryPropertyFlags.DeviceLocalBit);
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
    public GpuBuffer Staging { get; }

    /// <summary>Two ints a staging slot: the layer and the slot of the probe it blends into.</summary>
    public GpuBuffer Ids { get; }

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

    /// <summary>Clears every layer of both atlases, so every probe is uncaptured again.</summary>
    public void RecordClear(CommandBuffer cmd)
    {
        var api = _context.Api;
        api.MemoryBarrier(cmd,
            (PipelineStageFlags2.ComputeShaderBit | PipelineStageFlags2.FragmentShaderBit,
                AccessFlags2.ShaderStorageWriteBit | AccessFlags2.ShaderSampledReadBit | AccessFlags2.ShaderStorageReadBit),
            (PipelineStageFlags2.ClearBit, AccessFlags2.TransferWriteBit));
        var black = new ClearColorValue(0f, 0f, 0f, 0f);
        var cleared = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, 1, 0, Layers);
        api.CmdClearColorImage(cmd, _irradiance.Image, ImageLayout.General, &black, 1, &cleared);
        api.CmdClearColorImage(cmd, _depth.Image, ImageLayout.General, &black, 1, &cleared);
        api.MemoryBarrier(cmd, (PipelineStageFlags2.ClearBit, AccessFlags2.TransferWriteBit), Readers);
        CascadesWritten = false;
    }

    /// <summary>
    /// Writes each probe's layer and slot into <see cref="Ids"/>, two ints a probe, for the blend to read, and notes when
    /// a cascade is written. Returns false for an empty batch, which writes and blends nothing.
    /// </summary>
    public bool WriteIds(CommandBuffer cmd, IReadOnlyList<ProbeId> batch)
    {
        ArgumentNullException.ThrowIfNull(batch);
        if (batch.Count == 0)
        {
            return false;
        }

        ArgumentOutOfRangeException.ThrowIfGreaterThan(batch.Count, StagingSlots);

        // ids is two ints per probe, and StagingSlots keeps it well under CmdUpdateBuffer's 65,536 bytes.
        int count = batch.Count;
        int* ids = stackalloc int[count * 2];
        PackIds(batch, ids);

        // The last blend may still be reading the ids.
        var api = _context.Api;
        api.MemoryBarrier(cmd,
            (PipelineStageFlags2.ComputeShaderBit, AccessFlags2.ShaderStorageReadBit),
            (PipelineStageFlags2.AllTransferBit, AccessFlags2.TransferWriteBit));
        api.CmdUpdateBuffer(cmd, Ids.Handle, 0, (ulong)(count * 8), ids);
        return true;
    }

    private void PackIds(IReadOnlyList<ProbeId> batch, int* ids)
    {
        for (int i = 0; i < batch.Count; i++)
        {
            var id = batch[i];
            if (id.Cascade < 0 || id.Cascade >= Layers || id.Slot < 0 || id.Slot >= Columns * Rows)
            {
                throw new ArgumentOutOfRangeException(nameof(batch), id, "There is no such probe in the atlases.");
            }

            ids[i * 2] = id.Cascade;
            ids[i * 2 + 1] = id.Slot;
            if (id.Cascade < FixedGridLayer)
            {
                CascadesWritten = true;
            }
        }
    }

    public void Dispose()
    {
        _gpu.Destroy(_irradiance.Id);
        _gpu.Destroy(_depth.Id);
        Staging.Dispose();
        Ids.Dispose();
    }

    // A five-layer atlas, cleared: black, and every probe uncaptured. Without storage it still rests in General, where
    // the blend's copies and lighting expect it.
    private ((TextureId Id, Image Image) Atlas, ViewId View) CreateAtlas(int width, int height, GpuFormat format, bool storage)
    {
        var description = new TextureDescription(width, height, format,
            TextureUsage.CopySource | TextureUsage.CopyDestination | (storage ? TextureUsage.Storage : 0)) { Layers = Layers };
        var id = storage ? _gpu.CreateTexture(description) : _gpu.Bridge.CreateTexture(description, ImageLayout.General);
        var image = _gpu.Bridge.ImageOf(id);
        var view = _gpu.CreateView(id, default);
        var api = _context.Api;
        _context.SubmitAndWait(cmd =>
        {
            var black = new ClearColorValue(0f, 0f, 0f, 0f);
            var cleared = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, 1, 0, Layers);
            api.CmdClearColorImage(cmd, image, ImageLayout.General, &black, 1, &cleared);
            api.MemoryBarrier(cmd, (PipelineStageFlags2.ClearBit, AccessFlags2.TransferWriteBit), Readers);
        });
        return ((id, image), view);
    }
}
