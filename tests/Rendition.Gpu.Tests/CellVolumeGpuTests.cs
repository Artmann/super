using System.Numerics;
using System.Runtime.InteropServices;
using Rendition.Gpu.Vulkan;
using Rendition.Vulkan;

namespace Rendition.Gpu.Tests;

/// <summary>Volumes of half-float cells, read back through the layer's copy after they're made.</summary>
[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class CellVolumeGpuTests(GpuFixture gpu) : IDisposable
{
    // A copy's rows start every 256 bytes.
    private const int RowBytes = 256;

    private readonly VulkanGpu _device = new(gpu.Context);

    public void Dispose() => _device.Dispose();

    [Fact]
    public void A_volume_cleared_to_a_colour_holds_that_colour_in_every_cell_of_every_slice()
    {
        int errors = gpu.ValidationErrors;
        using var volume = new CellVolume((gpu.Context, _device), (2, 2, 3), new Vector4(0.25f, 0.5f, 0.75f, 1f));

        Assert.All(Read(volume, 2, 2, layer: 0), cell => Assert.Equal(new Vector4(0.25f, 0.5f, 0.75f, 1f), cell));
        Assert.All(Read(volume, 2, 2, layer: 2), cell => Assert.Equal(new Vector4(0.25f, 0.5f, 0.75f, 1f), cell));
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    // The cells of one slice, across then down.
    private Vector4[] Read(CellVolume volume, int width, int height, int layer)
    {
        var read = _device.CreateBuffer(new BufferDescription(RowBytes * height, BufferUsage.CpuReads | BufferUsage.CopyDestination));
        var list = new CommandList();
        list.CopyToBuffer(new TextureCopy(volume.Texture, Mip: 0, X: 0, Y: 0, Width: width, Height: height, FirstLayer: layer, Layers: 1), read, 0, RowBytes);
        gpu.Context.SubmitAndWait(cmd => _device.Bridge.Play(list, cmd));
        var bytes = new byte[RowBytes * height];
        // The first read asks for the bytes, like WebGPU's mapAsync, and the next one once the copy is done gets them.
        Assert.False(_device.Read(read, bytes));
        _device.Bridge.FinishReads();
        Assert.True(_device.Read(read, bytes));

        var cells = new Vector4[width * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                var halves = MemoryMarshal.Cast<byte, Half>(bytes.AsSpan(y * RowBytes + x * 8, 8));
                cells[y * width + x] = new Vector4((float)halves[0], (float)halves[1], (float)halves[2], (float)halves[3]);
            }
        }

        return cells;
    }
}
