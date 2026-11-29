using System.Numerics;
using System.Runtime.InteropServices;
using Rendition.Gpu;
using Rendition.Gpu.Vulkan;

namespace Rendition.Vulkan;

/// <summary>
/// A 3D texture of half-float RGBA cells, made by the GPU layer and in the general layout for good, that passes write
/// and sample: the volumetric fog's volumes, the grade's table and the artist's colour tables. It's cleared to a value
/// or filled when it's made, by writing its cells, since WebGPU has no way to clear a texture outside a render pass.
/// </summary>
internal sealed class CellVolume : IDisposable
{
    private readonly VulkanGpu _gpu;

    /// <summary>The volume's texture, which can be copied out of.</summary>
    public readonly TextureId Texture;

    /// <summary>The volume's view, resting in the general layout.</summary>
    public readonly ViewId Id;

    /// <summary>Makes a volume this many cells across, down and deep, cleared to <paramref name="clear"/>. Waits for the GPU.</summary>
    public CellVolume((VulkanContext Context, VulkanGpu Gpu) device, (int X, int Y, int Z) size, Vector4 clear)
        : this(device, size)
    {
        var slice = new Half[size.X * size.Y * 4];
        for (int i = 0; i < slice.Length; i++)
        {
            slice[i] = (Half)clear[i % 4];
        }

        for (int z = 0; z < size.Z; z++)
        {
            WriteSlice(z, slice);
        }

        _gpu.Bridge.FlushWrites();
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
            WriteSlice(z, cells.Slice(z * slice, slice));
        }

        _gpu.Bridge.FlushWrites();
    }

    private CellVolume((VulkanContext Context, VulkanGpu Gpu) device, (int X, int Y, int Z) size)
    {
        _gpu = device.Gpu;
        Texture = _gpu.CreateTexture(new TextureDescription(size.X, size.Y, GpuFormat.Rgba16Float,
            TextureUsage.Storage | TextureUsage.CopyDestination | TextureUsage.CopySource) { Layers = size.Z, Volume = true });
        Id = _gpu.CreateView(Texture, default);
    }

    public void Dispose() => _gpu.Destroy(Texture);

    // One slice of the volume, deep in it by z, written as cells across then down.
    private void WriteSlice(int z, ReadOnlySpan<Half> cells) =>
        _gpu.WriteTexture(Texture, new TextureWrite(Layer: z), MemoryMarshal.AsBytes(cells));
}
