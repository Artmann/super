using Rendition.Gpu.Vulkan;
using Rendition.Passes;
using Silk.NET.Vulkan;

namespace Rendition.Gpu.Tests;

/// <summary>Textures filled with <see cref="GpuDevice.WriteTexture"/>.</summary>
[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class GpuLayerWriteGpuTests(GpuFixture gpu)
{
    private const int Size = 4;
    private const TextureUsage Written = TextureUsage.CopyDestination | TextureUsage.CopySource;

    [Fact]
    public void A_written_texture_reads_back_as_the_bytes_written()
    {
        int errors = gpu.ValidationErrors;
        using var device = new VulkanGpu(gpu.Context);
        var texture = device.CreateTexture(new TextureDescription(Size, Size, GpuFormat.Rgba8Unorm, Written));
        byte[] pattern = LayerImages.Pattern(Size);

        device.WriteTexture(texture, default, pattern);
        device.Bridge.FlushWrites();

        Assert.Equal(pattern, Read(device, texture, Size));
        device.Destroy(texture);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_band_write_leaves_the_rows_outside_it_as_they_were()
    {
        int errors = gpu.ValidationErrors;
        using var device = new VulkanGpu(gpu.Context);
        var texture = device.CreateTexture(new TextureDescription(Size, Size, GpuFormat.Rgba8Unorm, Written));
        byte[] pattern = LayerImages.Pattern(Size);
        device.WriteTexture(texture, default, pattern);
        device.Bridge.FlushWrites();

        var band = Enumerable.Repeat((byte)7, Size * 2 * 4).ToArray();
        device.WriteTexture(texture, new TextureWrite(FirstRow: 1, Rows: 2), band);
        device.Bridge.FlushWrites();

        int row = Size * 4;
        byte[] pixels = Read(device, texture, Size);
        Assert.Equal(pattern[..row], pixels[..row]);
        Assert.Equal(band, pixels[row..(row * 3)]);
        Assert.Equal(pattern[(row * 3)..], pixels[(row * 3)..]);
        device.Destroy(texture);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_write_to_one_mip_of_one_layer_leaves_the_others_as_they_were()
    {
        int errors = gpu.ValidationErrors;
        using var device = new VulkanGpu(gpu.Context);
        var texture = device.CreateTexture(new TextureDescription(Size * 2, Size * 2, GpuFormat.Rgba8Unorm, Written) { Mips = 2, Layers = 2 });
        var grey = Enumerable.Repeat((byte)100, Size * Size * 4).ToArray();
        for (int layer = 0; layer < 2; layer++)
        {
            device.WriteTexture(texture, new TextureWrite(Mip: 1, Layer: layer), grey);
        }

        device.Bridge.FlushWrites();

        byte[] pattern = LayerImages.Pattern(Size);
        device.WriteTexture(texture, new TextureWrite(Mip: 1, Layer: 1), pattern);
        device.Bridge.FlushWrites();

        Assert.Equal(grey, Read(device, texture, Size, mip: 1, layer: 0));
        Assert.Equal(pattern, Read(device, texture, Size, mip: 1, layer: 1));
        device.Destroy(texture);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_texture_made_for_writes_is_ready_to_sample_once_the_writes_are_recorded()
    {
        int errors = gpu.ValidationErrors;
        using var device = new VulkanGpu(gpu.Context);
        using var pass = new FullscreenPass(device, "bloom_down.frag", [GpuFormat.Rgba8Unorm]);
        var source = device.CreateTexture(new TextureDescription(Size * 2, Size * 2, GpuFormat.Rgba8Unorm, TextureUsage.CopyDestination));
        var unwritten = device.CreateTexture(new TextureDescription(Size * 2, Size * 2, GpuFormat.Rgba8Unorm, TextureUsage.CopyDestination));
        var target = device.CreateTexture(new TextureDescription(Size, Size, GpuFormat.Rgba8Unorm, TextureUsage.RenderTarget));
        device.WriteTexture(source, default, LayerImages.Pattern(Size * 2));
        var sampler = device.CreateSampler(new SamplerDescription(SamplerFilter.Linear));
        var commands = new CommandList();
        BindGroupId[] groups =
        [
            device.CreateBindGroup(pass.Pipeline, 0, [Bind.Image("sourceTexture", device.CreateView(source, default), sampler)]),
            device.CreateBindGroup(pass.Pipeline, 0, [Bind.Image("sourceTexture", device.CreateView(unwritten, default), sampler)]),
        ];
        foreach (var group in groups)
        {
            pass.Record(commands, [new ColorTarget(device.CreateView(target, default), LoadOp.DontCare, default)], [group], []);
        }

        // As a frame does: the writes, and the first moves of the textures made since the last frame, go first.
        var retire = new List<IDisposable>();
        gpu.Context.SubmitAndWait(cmd =>
        {
            device.Bridge.RecordWrites(cmd, retire);
            device.Bridge.Play(commands, cmd);
        });

        Assert.Single(retire);
        retire.ForEach(staging => staging.Dispose());
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void Destroying_a_texture_before_its_write_lands_drops_the_write()
    {
        int errors = gpu.ValidationErrors;
        using var device = new VulkanGpu(gpu.Context);
        var texture = device.CreateTexture(new TextureDescription(Size, Size, GpuFormat.Rgba8Unorm, Written));
        device.WriteTexture(texture, default, LayerImages.Pattern(Size));

        device.Destroy(texture);
        var retire = new List<IDisposable>();
        gpu.Context.SubmitAndWait(cmd => device.Bridge.RecordWrites(cmd, retire));

        Assert.Empty(retire);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_write_of_the_wrong_size_throws()
    {
        using var device = new VulkanGpu(gpu.Context);
        var texture = device.CreateTexture(new TextureDescription(Size, Size, GpuFormat.Rgba8Unorm, Written));

        var error = Assert.Throws<ArgumentException>(() => device.WriteTexture(texture, new TextureWrite(Rows: 2), new byte[10]));

        Assert.Equal("Rows 0 to 2 of mip 0 are 4 wide in Rgba8Unorm, which is 32 bytes, but 10 were given. (Parameter 'bytes')", error.Message);
        device.Destroy(texture);
    }

    [Fact]
    public void A_band_that_splits_a_block_row_throws()
    {
        using var device = new VulkanGpu(gpu.Context);
        var texture = device.CreateTexture(new TextureDescription(Size * 2, Size * 2, GpuFormat.Bc7RgbaUnorm, Written));

        var error = Assert.Throws<ArgumentException>(() => device.WriteTexture(texture, new TextureWrite(FirstRow: 2, Rows: 4), new byte[32]));

        Assert.Equal("Bc7RgbaUnorm is in blocks of 4 rows, so a band starts on one and holds whole ones unless it reaches the bottom, " +
            "but rows 2 to 6 were given. (Parameter 'write')", error.Message);
        device.Destroy(texture);
    }

    private byte[] Read(VulkanGpu device, TextureId texture, int size, uint mip = 0, uint layer = 0) =>
        LayerImages.Read(gpu.Context, device.Bridge.ImageOf(texture), new Extent2D((uint)size, (uint)size), mip, layer);
}
