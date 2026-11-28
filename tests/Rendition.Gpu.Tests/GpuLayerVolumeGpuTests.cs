using Rendition.Gpu.Vulkan;
using Rendition.Vulkan;
using Silk.NET.Vulkan;

namespace Rendition.Gpu.Tests;

/// <summary>Volumes, cube arrays and textures that rest where their own code moves them, made by the layer.</summary>
[Collection(GpuCollection.Name)]
[Trait("Needs", "GPU")]
public sealed class GpuLayerVolumeGpuTests(GpuFixture gpu)
{
    [Fact]
    public void A_volume_reads_back_the_slices_written_into_it()
    {
        int errors = gpu.ValidationErrors;
        using var device = new VulkanGpu(gpu.Context);
        var volume = device.CreateTexture(new TextureDescription(4, 2, GpuFormat.Rgba8Unorm,
            TextureUsage.Storage | TextureUsage.CopyDestination | TextureUsage.CopySource) { Layers = 3, Volume = true });
        device.CreateView(volume, default);
        byte[][] slices = [.. Enumerable.Range(0, 3).Select(slice => Enumerable.Range(0, 4 * 2 * 4).Select(i => (byte)(slice * 50 + i)).ToArray())];

        for (int slice = 0; slice < 3; slice++)
        {
            device.WriteTexture(volume, new TextureWrite(Layer: slice), slices[slice]);
        }

        device.Bridge.FlushWrites();

        for (int slice = 0; slice < 3; slice++)
        {
            Assert.Equal(slices[slice], ReadSlice(device.Bridge.ImageOf(volume), slice));
        }

        device.Destroy(volume);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_cube_view_of_twelve_layers_is_a_cube_array()
    {
        int errors = gpu.ValidationErrors;
        using var device = new VulkanGpu(gpu.Context);
        var made = new TextureDescription(4, 4, GpuFormat.Rgba16Float, TextureUsage.CopyDestination) { Layers = 12, Cube = true };
        var cubes = device.CreateTexture(made);

        device.CreateView(cubes, new ViewDescription { Cube = true });
        device.CreateView(cubes, new ViewDescription(BaseLayer: 6, Layers: 6) { Cube = true });

        Assert.Equal(ImageViewType.TypeCubeArray, VulkanImages.TypeOf(made, new ViewDescription { Cube = true }, 12));
        Assert.Equal(ImageViewType.TypeCube, VulkanImages.TypeOf(made, new ViewDescription { Cube = true }, 6));
        device.Destroy(cubes);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_volumes_view_is_three_dimensional()
    {
        var made = new TextureDescription(4, 4, GpuFormat.Rgba16Float, TextureUsage.Storage) { Layers = 4, Volume = true };

        Assert.Equal(ImageViewType.Type3D, VulkanImages.TypeOf(made, default, 1));
    }

    [Fact]
    public unsafe void A_texture_made_to_rest_sampled_is_placed_there()
    {
        int errors = gpu.ValidationErrors;
        var context = gpu.Context;
        using var device = new VulkanGpu(context);
        var texture = device.Bridge.CreateTexture(
            new TextureDescription(4, 4, GpuFormat.Rgba16Float, TextureUsage.Storage) { Layers = 6, Cube = true }, ImageLayout.ShaderReadOnlyOptimal);
        var image = device.Bridge.ImageOf(texture);

        // As the probe blur does: from sampled to written by compute, and back.
        context.SubmitAndWait(cmd =>
        {
            var toGeneral = new ImageTransition(image, ImageAspectFlags.ColorBit, ImageLayout.ShaderReadOnlyOptimal, ImageLayout.General) { LayerCount = 6 };
            context.Api.Transition(cmd, toGeneral, (PipelineStageFlags2.FragmentShaderBit, AccessFlags2.ShaderSampledReadBit),
                (PipelineStageFlags2.ComputeShaderBit, AccessFlags2.ShaderStorageWriteBit));
            context.Api.Transition(cmd, toGeneral with { From = ImageLayout.General, To = ImageLayout.ShaderReadOnlyOptimal },
                (PipelineStageFlags2.ComputeShaderBit, AccessFlags2.ShaderStorageWriteBit),
                (PipelineStageFlags2.FragmentShaderBit, AccessFlags2.ShaderSampledReadBit));
        });

        device.Destroy(texture);
        Assert.Equal(errors, gpu.ValidationErrors);
    }

    [Fact]
    public void A_view_that_picks_slices_of_a_volume_throws()
    {
        using var device = new VulkanGpu(gpu.Context);
        var volume = device.CreateTexture(new TextureDescription(4, 4, GpuFormat.Rgba16Float, TextureUsage.Storage) { Layers = 4, Volume = true });

        var error = Assert.Throws<ArgumentException>(() => device.CreateView(volume, new ViewDescription(BaseLayer: 1, Layers: 1)));

        Assert.Equal("A view of a volume covers all of its 4 slices, as one 3D view, but this picks slices 1+1. (Parameter 'description')", error.Message);
        device.Destroy(volume);
    }

    [Fact]
    public void A_cube_view_of_seven_layers_throws()
    {
        using var device = new VulkanGpu(gpu.Context);
        var cubes = device.CreateTexture(new TextureDescription(4, 4, GpuFormat.Rgba16Float, TextureUsage.CopyDestination) { Layers = 12, Cube = true });

        var error = Assert.Throws<ArgumentException>(() => device.CreateView(cubes, new ViewDescription(Layers: 7) { Cube = true }));

        Assert.Equal("A cube view is 6 layers a cube of a texture made as a cube, but this is 7 layers of one made as a cube. (Parameter 'description')",
            error.Message);
        device.Destroy(cubes);
    }

    // One slice of a 4 × 2 RGBA8 volume resting in General.
    private unsafe byte[] ReadSlice(Image image, int slice)
    {
        var context = gpu.Context;
        const int length = 4 * 2 * 4;
        using var buffer = GpuBuffer.CreateHostVisible(context, length, BufferUsageFlags.TransferDstBit);
        var handle = buffer.Handle;
        context.SubmitAndWait(cmd =>
        {
            var region = new BufferImageCopy
            {
                ImageSubresource = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, 0, 0, 1),
                ImageOffset = new Offset3D(0, 0, slice),
                ImageExtent = new Extent3D(4, 2, 1),
            };
            context.Api.MemoryBarrier(cmd, (PipelineStageFlags2.AllCommandsBit, AccessFlags2.MemoryWriteBit),
                (PipelineStageFlags2.CopyBit, AccessFlags2.TransferReadBit));
            context.Api.CmdCopyImageToBuffer(cmd, image, ImageLayout.General, handle, 1, &region);
        });

        return new ReadOnlySpan<byte>(buffer.Mapped, length).ToArray();
    }
}
