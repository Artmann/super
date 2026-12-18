using System.Numerics;
using System.Runtime.InteropServices;
using Rendition.Gpu.Vulkan;
using Rendition.Passes;
using Rendition.Vulkan;
using Silk.NET.Vulkan;

namespace Rendition.Gpu.Tests;

[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class MipDrawsGpuTests(GpuFixture gpu)
{
    private const uint Layers = 2;
    private const uint Mips = 3;
    private static readonly GpuExtent Square = new(4, 4);

    // Mip 0 of the first layer, by its red channel: four 2x2 blocks averaging 12, 44, 104 and 200, which average 90.
    private static readonly byte[] Reds =
    [
        0, 8, 40, 44,
        16, 24, 44, 48,
        100, 104, 196, 200,
        104, 108, 200, 204,
    ];

    // With multiview every layer of a mip is drawn in one pass, and without, a layer a pass, as in the browser.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Each_mip_is_the_average_of_the_four_texels_above_it(bool multiview)
    {
        using var single = multiview ? null : new GpuFixture(disableRayTracing: false, disableMultiview: true);
        var on = single ?? gpu;
        int errors = on.ValidationErrors;
        using var device = new VulkanGpu(on.Context);
        using var target = LayerTarget(device, Square);
        Upload(target.Image(), Square, Layer(0), 0, 0, on);
        Upload(target.Image(), Square, Layer(1), 0, 1, on);
        using var chain = new MipDraws(device, new MipImage(GpuFormat.Rgba8Unorm, Square, Mips, Layers, target.Texture));

        Play(device, chain.Record, on);

        // The second layer holds 255 minus the first in red and the first in green, so its averages follow.
        Assert.Equal(Pixels((12, 0), (44, 0), (104, 0), (200, 0)), Read(target.Image(), new GpuExtent(2, 2), 1, 0, on));
        Assert.Equal(Pixels((243, 12), (211, 44), (151, 104), (55, 200)), Read(target.Image(), new GpuExtent(2, 2), 1, 1, on));
        Assert.Equal(Pixels((90, 0)), Read(target.Image(), new GpuExtent(1, 1), 2, 0, on));
        Assert.Equal(Pixels((165, 90)), Read(target.Image(), new GpuExtent(1, 1), 2, 1, on));
        Assert.Equal(errors, on.ValidationErrors);
    }

    [Fact]
    public void A_chain_of_odd_sizes_matches_a_linear_blit()
    {
        int errors = gpu.ValidationErrors;
        var extent = new GpuExtent(5, 3);
        using var device = new VulkanGpu(gpu.Context);
        using var drawn = LayerTarget(device, extent, layers: 1, mips: 2);
        using var blitted = Target(extent, layers: 1, mips: 2);
        var pattern = Pattern(extent);
        Upload(drawn.Image(), extent, pattern, 0, 0);
        Upload(blitted.Image, extent, pattern, 0, 0);
        using var chain = new MipDraws(device, new MipImage(GpuFormat.Rgba8Unorm, extent, 2, 1, drawn.Texture));

        Play(device, chain.Record);
        Blit(blitted.Image, extent, new GpuExtent(2, 1));

        var expected = Read(blitted.Image, new GpuExtent(2, 1), 1, 0);
        var actual = Read(drawn.Image(), new GpuExtent(2, 1), 1, 0);
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.InRange(actual[i], expected[i] - 1, expected[i] + 1);
        }

        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public unsafe void A_view_drawn_to_moves_only_its_own_mip_and_layer()
    {
        int errors = gpu.ValidationErrors;
        using var device = new VulkanGpu(gpu.Context);
        using var target = Target(Square);
        var half = new GpuExtent(2, 2);
        Upload(target.Image, Square, Layer(0), 0, 0);
        Upload(target.Image, Square, Layer(1), 0, 1);
        Upload(target.Image, half, Pixels((1, 2), (3, 4), (5, 6), (7, 8)), 1, 0);
        var view = CreateView(target.Image, 1, 1);
        using var pass = new FullscreenPass(device, "solid_color.frag", [GpuFormat.Rgba8Unorm]);
        var color = new Vector4(0f, 1f, 0f, 1f);
        var commands = new CommandList();
        var adopted = device.Bridge.Adopt(new AdoptedView(view, target.Image, half) { Mip = 1, Layer = 1 });
        pass.Record(commands, [new ColorTarget(adopted, LoadOp.DontCare, default)], [], MemoryMarshal.AsBytes(new ReadOnlySpan<Vector4>(in color)));

        gpu.Context.SubmitAndWait(cmd => device.Bridge.Play(commands, cmd));
        gpu.Context.Api.DestroyImageView(gpu.Context.Device, view, null);

        Assert.Equal(Pixels((0, 255), (0, 255), (0, 255), (0, 255)), Read(target.Image, half, 1, 1));
        Assert.Equal(Pixels((1, 2), (3, 4), (5, 6), (7, 8)), Read(target.Image, half, 1, 0));
        Assert.Equal(Layer(0), Read(target.Image, Square, 0, 0));
        Assert.Equal(Layer(1), Read(target.Image, Square, 0, 1));
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void Copying_into_mip_0_keeps_every_texel()
    {
        int errors = gpu.ValidationErrors;
        var extent = new GpuExtent(5, 3);
        using var device = new VulkanGpu(gpu.Context);
        using var source = LayerTarget(device, extent, layers: 1, mips: 1);
        using var target = LayerTarget(device, extent, layers: 1, mips: 2);
        Upload(source.Image(), extent, Pattern(extent), 0, 0);
        using var chain = new MipDraws(device, new MipImage(GpuFormat.Rgba8Unorm, extent, 2, 1, target.Texture), copyFrom: source.Id);

        Play(device, chain.Record);

        Assert.Equal(Pattern(extent), Read(target.Image(), extent, 0, 0));
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    // The first layer holds the reds above; the second 255 minus them, with the reds in green.
    private static byte[] Layer(int layer)
    {
        var pixels = new byte[Reds.Length * 4];
        for (int i = 0; i < Reds.Length; i++)
        {
            pixels[i * 4] = layer == 0 ? Reds[i] : (byte)(255 - Reds[i]);
            pixels[i * 4 + 1] = layer == 0 ? (byte)0 : Reds[i];
            pixels[i * 4 + 3] = 255;
        }

        return pixels;
    }

    private static byte[] Pixels(params (byte Red, byte Green)[] pixels) =>
        pixels.SelectMany(pixel => new[] { pixel.Red, pixel.Green, (byte)0, (byte)255 }).ToArray();

    private static byte[] Pattern(GpuExtent extent)
    {
        int count = (int)(extent.Width * extent.Height);
        var pixels = new byte[count * 4];
        for (int i = 0; i < count; i++)
        {
            pixels[i * 4] = (byte)(i * 17);
            pixels[i * 4 + 1] = (byte)(250 - i * 13);
            pixels[i * 4 + 2] = (byte)(i * 61 % 256);
            pixels[i * 4 + 3] = 255;
        }

        return pixels;
    }

    // On the shared fixture, or on the one given.
    private void Play(VulkanGpu device, Action<CommandList> record, GpuFixture? on = null)
    {
        var commands = new CommandList();
        record(commands);
        (on ?? gpu).Context.SubmitAndWait(cmd => device.Bridge.Play(commands, cmd));
    }

    // What CmdBlitImage with a linear filter makes of mip 0, for comparison: left resting ready to sample.
    private unsafe void Blit(Image image, GpuExtent from, GpuExtent to)
    {
        var api = gpu.Context.Api;
        gpu.Context.SubmitAndWait(cmd =>
        {
            api.Transition(cmd, new ImageTransition(image, ImageAspectFlags.ColorBit, ImageLayout.ShaderReadOnlyOptimal, ImageLayout.TransferSrcOptimal),
                (PipelineStageFlags2.AllCommandsBit, AccessFlags2.MemoryWriteBit), (PipelineStageFlags2.BlitBit, AccessFlags2.TransferReadBit));
            api.Transition(cmd, new ImageTransition(image, ImageAspectFlags.ColorBit, ImageLayout.Undefined, ImageLayout.TransferDstOptimal) { BaseMip = 1 },
                (PipelineStageFlags2.None, AccessFlags2.None), (PipelineStageFlags2.BlitBit, AccessFlags2.TransferWriteBit));
            var blit = new ImageBlit
            {
                SrcSubresource = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, 0, 0, 1),
                DstSubresource = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, 1, 0, 1),
            };
            blit.SrcOffsets[1] = new Offset3D((int)from.Width, (int)from.Height, 1);
            blit.DstOffsets[1] = new Offset3D((int)to.Width, (int)to.Height, 1);
            api.CmdBlitImage(cmd, image, ImageLayout.TransferSrcOptimal, image, ImageLayout.TransferDstOptimal, 1, &blit, Filter.Linear);
            api.Transition(cmd, new ImageTransition(image, ImageAspectFlags.ColorBit, ImageLayout.TransferSrcOptimal, ImageLayout.ShaderReadOnlyOptimal),
                (PipelineStageFlags2.BlitBit, AccessFlags2.TransferReadBit), (PipelineStageFlags2.AllCommandsBit, AccessFlags2.ShaderSampledReadBit));
            api.Transition(cmd, new ImageTransition(image, ImageAspectFlags.ColorBit, ImageLayout.TransferDstOptimal, ImageLayout.ShaderReadOnlyOptimal) { BaseMip = 1 },
                (PipelineStageFlags2.BlitBit, AccessFlags2.TransferWriteBit), (PipelineStageFlags2.AllCommandsBit, AccessFlags2.ShaderSampledReadBit));
        });
    }

    private unsafe ImageView CreateView(Image image, uint mip, uint layer)
    {
        var info = new ImageViewCreateInfo
        {
            SType = StructureType.ImageViewCreateInfo,
            Image = image,
            ViewType = ImageViewType.Type2D,
            Format = Format.R8G8B8A8Unorm,
            SubresourceRange = new ImageSubresourceRange(ImageAspectFlags.ColorBit, mip, 1, layer, 1),
        };
        gpu.Context.Api.CreateImageView(gpu.Context.Device, &info, null, out var view).Check();
        return view;
    }

    private RawTarget Target(GpuExtent extent, uint layers = Layers, uint mips = Mips) => new(
        gpu.Context, GpuFormat.Rgba8Unorm, extent,
        ImageUsageFlags.ColorAttachmentBit | ImageUsageFlags.TransferSrcBit | ImageUsageFlags.TransferDstBit, ImageAspectFlags.ColorBit,
        layers: layers, mips: mips);

    // A texture of the layer, as MipDraws draws only to those, which can also be filled and read back here.
    private static RenderTarget LayerTarget(VulkanGpu device, GpuExtent extent, uint layers = Layers, uint mips = Mips) => new(
        device, GpuFormat.Rgba8Unorm, extent, TextureUsage.RenderTarget | TextureUsage.CopySource | TextureUsage.CopyDestination, layers, mips);

    private void Upload(Image image, GpuExtent extent, byte[] pixels, uint mip, uint layer, GpuFixture? on = null) =>
        LayerImages.Upload((on ?? gpu).Context, image, extent.ToVulkan(), pixels, mip, layer);

    private byte[] Read(Image image, GpuExtent extent, uint mip, uint layer, GpuFixture? on = null) =>
        LayerImages.Read((on ?? gpu).Context, image, extent.ToVulkan(), mip, layer);
}
