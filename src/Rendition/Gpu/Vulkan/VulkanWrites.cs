using Rendition.Vulkan;
using Silk.NET.Vulkan;

namespace Rendition.Gpu.Vulkan;

/// <summary>
/// Texture writes waiting to be recorded, each with its bytes in its own staging buffer, and the first moves of textures
/// made only for writes. Such a texture isn't moved where it rests when it is made, as that would wait for the GPU;
/// the move rides the next recording instead, ahead of its writes.
/// </summary>
internal sealed unsafe class VulkanWrites(VulkanContext context) : IDisposable
{
    // A null staging buffer is the texture's first move alone.
    private readonly record struct Pending(VulkanTexture Texture, GpuBuffer? Staging, BufferImageCopy Region);

    private readonly List<Pending> _pending = [];

    /// <summary>How many writes and first moves wait for the next recording.</summary>
    public int Count => _pending.Count;

    /// <summary>Moves <paramref name="texture"/> where it rests on the next recording, before anything reads it.</summary>
    public void Place(VulkanTexture texture) => _pending.Add(new Pending(texture, null, default));

    public void Write(VulkanTexture texture, in TextureWrite write, ReadOnlySpan<byte> bytes)
    {
        var made = texture.Description;
        int rows = write.RowsIn(made, bytes.Length);
        var staging = GpuBuffer.CreateHostVisible(context, (ulong)bytes.Length, BufferUsageFlags.TransferSrcBit);
        bytes.CopyTo(new Span<byte>(staging.Mapped, bytes.Length));
        // A volume's layer is a depth slice.
        bool volume = made.Volume;
        var region = new BufferImageCopy
        {
            ImageSubresource = new ImageSubresourceLayers(texture.Aspect, (uint)write.Mip, volume ? 0 : (uint)write.Layer, 1),
            ImageOffset = new Offset3D(0, write.FirstRow, volume ? write.Layer : 0),
            ImageExtent = new Extent3D((uint)Math.Max(made.Width >> write.Mip, 1), (uint)rows, 1),
        };
        _pending.Add(new Pending(texture, staging, region));
    }

    /// <summary>Drops what waits for <paramref name="texture"/>, which is being destroyed, so nothing is copied into it.</summary>
    public void Drop(VulkanTexture texture)
    {
        for (int i = _pending.Count - 1; i >= 0; i--)
        {
            if (ReferenceEquals(_pending[i].Texture, texture))
            {
                // Nothing has read the staging buffer yet, so it can go at once.
                _pending[i].Staging?.Dispose();
                _pending.RemoveAt(i);
            }
        }
    }

    /// <summary>
    /// Records every waiting move and write, in the order they were asked for, and hands the staging buffers to
    /// <paramref name="retire"/>, which disposes them once the command buffer has run.
    /// </summary>
    public void Record(CommandBuffer cmd, List<IDisposable> retire)
    {
        foreach (var pending in _pending)
        {
            var texture = pending.Texture;
            if (!texture.Placed)
            {
                context.Api.Transition(cmd, new ImageTransition(texture.Image, texture.Aspect, ImageLayout.Undefined, texture.Resting)
                    { MipCount = (uint)texture.Description.Mips, LayerCount = texture.ArrayLayers },
                    (PipelineStageFlags2.None, AccessFlags2.None), (PipelineStageFlags2.AllCommandsBit, AccessFlags2.MemoryReadBit));
                texture.Placed = true;
            }

            if (pending.Staging is { } staging)
            {
                Copy(cmd, texture, staging, pending.Region);
                retire.Add(staging);
            }
        }

        _pending.Clear();
    }

    /// <summary>Runs every waiting move and write now, and waits for them.</summary>
    public void Flush()
    {
        if (_pending.Count == 0)
        {
            return;
        }

        var retired = new List<IDisposable>();
        context.SubmitAndWait(cmd => Record(cmd, retired));
        retired.ForEach(staging => staging.Dispose());
    }

    public void Dispose()
    {
        foreach (var pending in _pending)
        {
            pending.Staging?.Dispose();
        }

        _pending.Clear();
    }

    private void Copy(CommandBuffer cmd, VulkanTexture texture, GpuBuffer staging, BufferImageCopy region)
    {
        var one = region.ImageSubresource;
        var into = new ImageTransition(texture.Image, texture.Aspect, texture.Resting, ImageLayout.TransferDstOptimal)
            { BaseMip = one.MipLevel, BaseLayer = one.BaseArrayLayer };
        // Only the stages that read a written texture wait on the copy and it on them, so a frame with writes still
        // overlaps the one before it. Tracing runs as compute.
        context.Api.Transition(cmd, into, (Readers, AccessFlags2.None), (PipelineStageFlags2.CopyBit, AccessFlags2.TransferWriteBit));
        context.Api.CmdCopyBufferToImage(cmd, staging.Handle, texture.Image, ImageLayout.TransferDstOptimal, 1, &region);
        context.Api.Transition(cmd, into with { From = ImageLayout.TransferDstOptimal, To = texture.Resting },
            (PipelineStageFlags2.CopyBit, AccessFlags2.TransferWriteBit), (Readers, AccessFlags2.ShaderSampledReadBit | AccessFlags2.TransferReadBit));
    }

    private const PipelineStageFlags2 Readers = PipelineStageFlags2.VertexShaderBit | PipelineStageFlags2.FragmentShaderBit
        | PipelineStageFlags2.ComputeShaderBit | PipelineStageFlags2.CopyBit;
}
