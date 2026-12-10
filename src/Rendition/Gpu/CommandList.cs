namespace Rendition.Gpu;

/// <summary>The commands a <see cref="CommandList"/> records. Each is written as its number followed by its arguments.</summary>
internal enum Command
{
    BeginRenderPass = 1,
    EndPass,
    SetPipeline,
    SetBindGroup,
    SetVertexBuffer,
    SetIndexBuffer,
    SetViewport,
    SetScissor,
    SetConstants,
    Draw,
    DrawIndexed,
    BeginComputePass,
    Dispatch,
    ClearBuffer,
    DrawIndirect,
    CopyBuffer,
    WriteTimestamp,
    CopyTextureToBuffer,
    CopyTextureToTexture,
    DrawIndexedIndirect,
}

/// <summary>
/// Drawing work written down as ints, for a device to play later. The Vulkan backend plays it
/// into a command buffer; the browser backend hands the whole array to JavaScript in one call.
/// The array is kept between frames, so recording allocates nothing once it has grown.
/// </summary>
internal sealed class CommandList
{
    private readonly CommandWords _words = new();

    /// <summary>Everything recorded since the last <see cref="Reset"/>.</summary>
    public ReadOnlySpan<int> Words => _words.All;

    public void Reset() => _words.Clear();

    /// <summary>
    /// Writes <see cref="Command.BeginRenderPass"/>, the colour target count, six words per colour
    /// target (view, load, clear x, y, z, w) and four for depth (view, load, clear, read-only).
    /// Without depth the four words are zero.
    /// </summary>
    public void BeginRenderPass(ReadOnlySpan<ColorTarget> colors, in DepthTarget? depth)
    {
        _words.Begin(PassKind.Render, nameof(BeginRenderPass));
        var words = _words.Take(2 + colors.Length * 6 + 4);
        words[0] = (int)Command.BeginRenderPass;
        words[1] = colors.Length;
        for (int i = 0; i < colors.Length; i++)
        {
            var color = colors[i];
            var at = words.Slice(2 + i * 6, 6);
            at[0] = color.View.Value;
            at[1] = (int)color.Load;
            at[2] = BitConverter.SingleToInt32Bits(color.Clear.X);
            at[3] = BitConverter.SingleToInt32Bits(color.Clear.Y);
            at[4] = BitConverter.SingleToInt32Bits(color.Clear.Z);
            at[5] = BitConverter.SingleToInt32Bits(color.Clear.W);
        }

        var depthWords = words[^4..];
        depthWords.Clear();
        if (depth is { } target)
        {
            depthWords[0] = target.View.Value;
            depthWords[1] = (int)target.Load;
            depthWords[2] = BitConverter.SingleToInt32Bits(target.Clear);
            depthWords[3] = target.ReadOnly ? 1 : 0;
        }
    }

    public void BeginComputePass()
    {
        _words.Begin(PassKind.Compute, nameof(BeginComputePass));
        _words.Write(Command.BeginComputePass, ReadOnlySpan<int>.Empty);
    }

    public void EndPass()
    {
        _words.End();
        _words.Write(Command.EndPass, ReadOnlySpan<int>.Empty);
    }

    public void SetPipeline(PipelineId pipeline) => _words.Write(Command.SetPipeline, [pipeline.Value]);

    public void SetBindGroup(int group, BindGroupId bindGroup) =>
        _words.Write(Command.SetBindGroup, [group, bindGroup.Value]);

    public void SetVertexBuffer(int slot, BufferId buffer, int offset) =>
        _words.Write(Command.SetVertexBuffer, [slot, buffer.Value, offset]);

    /// <summary>Binds 32-bit indices, the only kind the renderer uses.</summary>
    public void SetIndexBuffer(BufferId buffer, int offset) =>
        _words.Write(Command.SetIndexBuffer, [buffer.Value, offset]);

    /// <summary>
    /// Maps clip space onto this rectangle of the targets, in pixels, with depth kept from 0 to 1. Until a pass sets
    /// one it covers the whole of its first target. Only inside a render pass.
    /// </summary>
    public void SetViewport(float x, float y, float width, float height)
    {
        _words.Require(PassKind.Render, "SetViewport was called outside a render pass.");
        _words.Write(Command.SetViewport, [
            BitConverter.SingleToInt32Bits(x), BitConverter.SingleToInt32Bits(y),
            BitConverter.SingleToInt32Bits(width), BitConverter.SingleToInt32Bits(height)]);
    }

    /// <summary>Draws only inside this rectangle of the targets, in pixels. Until a pass sets one it is the whole of its first target. Only inside a render pass.</summary>
    public void SetScissor(int x, int y, int width, int height)
    {
        _words.Require(PassKind.Render, "SetScissor was called outside a render pass.");
        _words.Write(Command.SetScissor, [x, y, width, height]);
    }

    /// <summary>Sets the pipeline's constants from the start. See <see cref="SetConstants(int, ReadOnlySpan{byte})"/>.</summary>
    public void SetConstants(ReadOnlySpan<byte> bytes) => SetConstants(0, bytes);

    /// <summary>
    /// Sets the pipeline's constants from byte <paramref name="offset"/> on, leaving the others as they were. Writes the
    /// offset, the byte count and the bytes four to a word in memory order, with the last word padded with zeros.
    /// </summary>
    public void SetConstants(int offset, ReadOnlySpan<byte> bytes)
    {
        if (offset < 0 || offset % 4 != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(offset), offset,
                $"Constants go a whole number of four-byte words from the start, not at byte {offset}.");
        }

        _words.Write(Command.SetConstants, offset, bytes);
    }

    public void Draw(int vertexCount, int instanceCount, int firstVertex, int firstInstance) =>
        _words.Write(Command.Draw, [vertexCount, instanceCount, firstVertex, firstInstance]);

    public void DrawIndexed(int indexCount, int instanceCount, int firstIndex, int baseVertex, int firstInstance) =>
        _words.Write(Command.DrawIndexed, [indexCount, instanceCount, firstIndex, baseVertex, firstInstance]);

    /// <summary>
    /// Draws with the vertex count, instance count, first vertex and first instance that four uints of
    /// <paramref name="buffer"/> hold from <paramref name="offset"/>, as a dispatch before the pass wrote them. An
    /// <paramref name="indexed"/> draw reads five: the index count, instance count, first index, base vertex and first
    /// instance.
    /// </summary>
    public void DrawIndirect(BufferId buffer, int offset, bool indexed = false)
    {
        _words.Require(PassKind.Render, "DrawIndirect was called outside a render pass.");
        _words.Write(indexed ? Command.DrawIndexedIndirect : Command.DrawIndirect, [buffer.Value, offset]);
    }

    public void Dispatch(int x, int y, int z) => _words.Write(Command.Dispatch, [x, y, z]);

    /// <summary>
    /// Copies <paramref name="size"/> bytes from <paramref name="source"/> to <paramref name="destination"/>, between
    /// passes, as WebGPU's <c>copyBufferToBuffer</c> does. WebGPU can't write a buffer from inside an encoder, so this
    /// is how a list resets what a dispatch counts into: from a buffer that holds the starting values. It is also how
    /// a buffer the GPU uses reaches one the CPU reads.
    /// </summary>
    public void Copy(BufferId source, int sourceOffset, BufferId destination, int destinationOffset, int size)
    {
        _words.Require(PassKind.None, "Copy was called inside a pass; copy between passes.");
        _words.Write(Command.CopyBuffer, [source.Value, sourceOffset, destination.Value, destinationOffset, size]);
    }

    /// <summary>
    /// Copies the texels <paramref name="copy"/> picks into <paramref name="destination"/> from
    /// <paramref name="destinationOffset"/>, between passes, as WebGPU's <c>copyTextureToBuffer</c> does: row after row,
    /// each <paramref name="bytesPerRow"/> after the last, and layer after layer, each <c>Height</c> rows after the last.
    /// A copy of more than one row or layer puts its rows a multiple of 256 bytes apart, as WebGPU asks. The texture is
    /// made with <see cref="TextureUsage.CopySource"/>.
    /// </summary>
    public void Copy(in TextureCopy copy, BufferId destination, int destinationOffset, int bytesPerRow)
    {
        _words.Require(PassKind.None, "Copy was called inside a pass; copy between passes.");
        if ((copy.Height > 1 || copy.Layers > 1) && bytesPerRow % 256 != 0)
        {
            throw new ArgumentException(
                $"A copy of more than one row puts its rows a multiple of 256 bytes apart, as WebGPU asks, not {bytesPerRow}.", nameof(bytesPerRow));
        }

        _words.Write(Command.CopyTextureToBuffer, [
            copy.Texture.Value, copy.Mip, copy.X, copy.Y, copy.Width, copy.Height, copy.FirstLayer, copy.Layers,
            destination.Value, destinationOffset, bytesPerRow]);
    }

    /// <summary>
    /// Copies the texels <paramref name="source"/> picks into the place <paramref name="destination"/> picks, between
    /// passes, as WebGPU's <c>copyTextureToTexture</c> does. Both pick the same size, the textures share a format, and
    /// they are made with <see cref="TextureUsage.CopySource"/> and <see cref="TextureUsage.CopyDestination"/>.
    /// </summary>
    public void Copy(in TextureCopy source, in TextureCopy destination)
    {
        _words.Require(PassKind.None, "Copy was called inside a pass; copy between passes.");
        if (source.Width != destination.Width || source.Height != destination.Height || source.Layers != destination.Layers)
        {
            throw new ArgumentException(
                $"A texture copy moves the same size it takes, as WebGPU's does: {source.Width} by {source.Height} by {source.Layers} " +
                $"into {destination.Width} by {destination.Height} by {destination.Layers}.", nameof(destination));
        }

        _words.Write(Command.CopyTextureToTexture, [
            source.Texture.Value, source.Mip, source.X, source.Y, source.Width, source.Height, source.FirstLayer, source.Layers,
            destination.Texture.Value, destination.Mip, destination.X, destination.Y, destination.FirstLayer]);
    }

    /// <summary>Sets <paramref name="size"/> bytes of <paramref name="buffer"/> from <paramref name="offset"/> to zero, between passes, as WebGPU's <c>clearBuffer</c> does.</summary>
    public void ClearBuffer(BufferId buffer, int offset, int size)
    {
        _words.Require(PassKind.None, "ClearBuffer was called inside a pass; clear a buffer between passes.");
        _words.Write(Command.ClearBuffer, [buffer.Value, offset, size]);
    }

    /// <summary>
    /// Writes the time into query <paramref name="index"/> of <paramref name="set"/> once the work before has run,
    /// between passes. WebGPU writes it as the next pass's <c>timestampWrites</c> begin; see "GPU layer" in docs/design/gpu-layer.md.
    /// </summary>
    public void WriteTimestamp(QuerySetId set, int index)
    {
        _words.Require(PassKind.None, "WriteTimestamp was called inside a pass; mark the time between passes.");
        _words.Write(Command.WriteTimestamp, [set.Value, index]);
    }
}

/// <summary>Commands made of others.</summary>
internal static class CommandListExtensions
{
    /// <summary>How many words the command at the start of <paramref name="words"/> takes, as <see cref="CommandList"/> writes them.</summary>
    public static int LengthOf(ReadOnlySpan<int> words) => (Command)words[0] switch
    {
        Command.BeginRenderPass => 2 + words[1] * 6 + 4,
        Command.SetConstants => 3 + (words[2] + 3) / 4,
        var command when (uint)command < (uint)Lengths.Length && Lengths[(int)command] > 0 => Lengths[(int)command],
        var command => throw new NotSupportedException($"There is no command {command}."),
    };

    // The words each command of a fixed size takes, its number included, by Command; 0 for the two that vary and for
    // the number no command has.
    private static readonly int[] Lengths =
    [
        0, // none
        0, // BeginRenderPass
        1, // EndPass
        2, // SetPipeline
        3, // SetBindGroup
        4, // SetVertexBuffer
        3, // SetIndexBuffer
        5, // SetViewport
        5, // SetScissor
        0, // SetConstants
        5, // Draw
        6, // DrawIndexed
        1, // BeginComputePass
        4, // Dispatch
        4, // ClearBuffer
        3, // DrawIndirect
        6, // CopyBuffer
        3, // WriteTimestamp
        12, // CopyTextureToBuffer
        14, // CopyTextureToTexture
        3, // DrawIndexedIndirect
    ];

    /// <summary>Sets each of <paramref name="bindGroups"/> at its index, where an id of 0 leaves that group unset.</summary>
    public static void SetBindGroups(this CommandList commands, ReadOnlySpan<BindGroupId> bindGroups)
    {
        for (int group = 0; group < bindGroups.Length; group++)
        {
            if (bindGroups[group].Value != 0)
            {
                commands.SetBindGroup(group, bindGroups[group]);
            }
        }
    }
}
