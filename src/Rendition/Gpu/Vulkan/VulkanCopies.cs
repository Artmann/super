using Rendition.Vulkan;
using Silk.NET.Vulkan;

namespace Rendition.Gpu.Vulkan;

/// <summary>
/// Plays the copies a <see cref="CommandList"/> makes between passes, into buffers: from a buffer, and from a texture's
/// texels. A copy into a buffer whose read is out throws, as WebGPU can't copy into a buffer it is mapping, and what a
/// copy writes is made visible to the CPU too, for a buffer it reads.
/// </summary>
internal sealed unsafe class VulkanCopies(Vk api, IdTable<AdoptedBuffer> buffers, VulkanImages images, VulkanReads reads)
{
    /// <summary>Plays a <see cref="Command.CopyBuffer"/> whose words follow it, after the work before it.</summary>
    public void Buffer(CommandBuffer cmd, ReadOnlySpan<int> words, (PipelineStageFlags2 Stage, AccessFlags2 Access) users)
    {
        reads.CheckCopy(words[3]);
        var region = new BufferCopy((ulong)words[2], (ulong)words[4], (ulong)words[5]);
        api.MemoryBarrier(cmd, users, Copying);
        api.CmdCopyBuffer(cmd, buffers[words[1]].Buffer, buffers[words[3]].Buffer, 1, &region);
        api.MemoryBarrier(cmd, Copying, WithHost(users));
    }

    /// <summary>
    /// Plays a <see cref="Command.CopyTextureToBuffer"/> whose words follow it: the texture moves from where it rests to
    /// be copied from, after the work before it, and back.
    /// </summary>
    public void Texture(CommandBuffer cmd, ReadOnlySpan<int> words, (PipelineStageFlags2 Stage, AccessFlags2 Access) users)
    {
        var texture = images.TextureOf(new TextureId(words[1]));
        var (mip, width, height, firstLayer, layers) = (words[2], words[5], words[6], words[7], words[8]);
        int bytesPerRow = words[11];
        reads.CheckCopy(words[9]);
        var format = texture.Description.Format;
        // A block-compressed format's rows are counted in blocks, four texels apart.
        int block = GpuFormats.BlockRows(format);
        int rowBytes = GpuFormats.Size(format, width, block);
        if (rowBytes > bytesPerRow)
        {
            throw new ArgumentException($"A row of {width} texels of {format} takes {rowBytes} bytes, more than the {bytesPerRow} a row is given.", nameof(words));
        }

        // A volume's layers are depth slices of its one layer.
        bool volume = texture.Description.Volume;
        var (baseLayer, layerCount, depth) = volume ? (0u, 1u, (uint)layers) : ((uint)firstLayer, (uint)layers, 1u);
        var layout = new ImageTransition(texture.Image, texture.Aspect, texture.Resting, ImageLayout.TransferSrcOptimal)
        {
            BaseMip = (uint)mip,
            BaseLayer = baseLayer,
            LayerCount = layerCount,
        };
        api.Transition(cmd, layout, users, Copying);
        var region = new BufferImageCopy
        {
            BufferOffset = (ulong)words[10],
            BufferRowLength = (uint)(bytesPerRow / GpuFormats.Size(format, block, block) * block),
            BufferImageHeight = (uint)height,
            ImageSubresource = new ImageSubresourceLayers(texture.Aspect, (uint)mip, baseLayer, layerCount),
            ImageOffset = new Offset3D(words[3], words[4], volume ? firstLayer : 0),
            ImageExtent = new Extent3D((uint)width, (uint)height, depth),
        };
        api.CmdCopyImageToBuffer(cmd, texture.Image, ImageLayout.TransferSrcOptimal, buffers[words[9]].Buffer, 1, &region);
        api.MemoryBarrier(cmd, Copying, WithHost(users));
        api.Transition(cmd, layout with { From = ImageLayout.TransferSrcOptimal, To = texture.Resting }, Copying, users);
    }

    // The work after a copy, and the CPU, which may read what it wrote.
    private static (PipelineStageFlags2 Stage, AccessFlags2 Access) WithHost((PipelineStageFlags2 Stage, AccessFlags2 Access) users) =>
        (users.Stage | PipelineStageFlags2.HostBit, users.Access | AccessFlags2.HostReadBit);

    private static readonly (PipelineStageFlags2 Stage, AccessFlags2 Access) Copying = (
        PipelineStageFlags2.CopyBit, AccessFlags2.TransferReadBit | AccessFlags2.TransferWriteBit);
}
