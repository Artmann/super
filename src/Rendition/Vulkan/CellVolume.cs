using System.Numerics;
using System.Runtime.InteropServices;
using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Silk.NET.Vulkan;

namespace Rendition.Vulkan;

/// <summary>
/// A 3D texture of half-float RGBA cells, made by the GPU layer and in the general layout for good, that passes write
/// and sample: the volumetric fog's volumes, the grade's table and the artist's colour tables. It's cleared to a value
/// or filled when it's made.
/// </summary>
internal sealed unsafe class CellVolume : IDisposable
{
    private readonly VulkanContext _context;
    private readonly VulkanGpu _gpu;
    private readonly Image _image;

    /// <summary>The volume's texture, which can be copied out of.</summary>
    public readonly TextureId Texture;

    /// <summary>The volume's view, resting in the general layout.</summary>
    public readonly ViewId Id;

    /// <summary>The raw handle of <see cref="Id"/>, for the sets still written outside the layer.</summary>
    public ImageView View => _gpu.Bridge.HandleOf(Id);

    /// <summary>Makes a volume this many cells across, down and deep, cleared to <paramref name="clear"/>. Waits for the GPU.</summary>
    public CellVolume((VulkanContext Context, VulkanGpu Gpu) device, (int X, int Y, int Z) size, Vector4 clear)
        : this(device, size)
    {
        Clear(clear);
    }

    /// <summary>
    /// Makes a volume this many cells across, down and deep, filled with <paramref name="cells"/>: four halves a cell,
    /// across first, then down, then deep. Waits for the GPU.
    /// </summary>
    public CellVolume((VulkanContext Context, VulkanGpu Gpu) device, (int X, int Y, int Z) size, ReadOnlySpan<Half> cells)
        : this(device, size)
    {
        int expected = size.X * size.Y * size.Z * 4;
        if (cells.Length != expected)
        {
            throw new ArgumentException($"A volume of {size.X} by {size.Y} by {size.Z} cells takes {expected} halves, not {cells.Length}.", nameof(cells));
        }

        int slice = size.X * size.Y * 4;
        for (int z = 0; z < size.Z; z++)
        {
            _gpu.WriteTexture(Texture, new TextureWrite(Layer: z), MemoryMarshal.AsBytes(cells.Slice(z * slice, slice)));
        }

        _gpu.Bridge.FlushWrites();
    }

    private CellVolume((VulkanContext Context, VulkanGpu Gpu) device, (int X, int Y, int Z) size)
    {
        (_context, _gpu) = device;
        Texture = _gpu.CreateTexture(new TextureDescription(size.X, size.Y, GpuFormat.Rgba16Float,
            TextureUsage.Storage | TextureUsage.CopyDestination | TextureUsage.CopySource) { Layers = size.Z, Volume = true });
        _image = _gpu.Bridge.ImageOf(Texture);
        Id = _gpu.CreateView(Texture, default);
    }

    public void Dispose() => _gpu.Destroy(Texture);

    // Clears the volume, which the layer has placed in the general layout, ready for the passes to read and write.
    private void Clear(Vector4 clear)
    {
        var api = _context.Api;
        var image = _image;
        _context.SubmitAndWait(cmd =>
        {
            var value = new ClearColorValue(clear.X, clear.Y, clear.Z, clear.W);
            var range = new ImageSubresourceRange(ImageAspectFlags.ColorBit, 0, 1, 0, 1);
            api.CmdClearColorImage(cmd, image, ImageLayout.General, &value, 1, &range);
            api.MemoryBarrier(cmd, (PipelineStageFlags2.ClearBit, AccessFlags2.TransferWriteBit),
                (PipelineStageFlags2.FragmentShaderBit | PipelineStageFlags2.ComputeShaderBit,
                AccessFlags2.ShaderSampledReadBit | AccessFlags2.ShaderStorageWriteBit | AccessFlags2.ShaderStorageReadBit));
        });
    }
}
