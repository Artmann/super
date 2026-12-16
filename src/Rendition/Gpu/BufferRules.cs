namespace Rendition.Gpu;

/// <summary>
/// What the layer asks of buffers, as WebGPU does, checked the same on every desktop backend so a mistake throws there
/// before it reaches the browser.
/// </summary>
internal static class BufferRules
{
    /// <summary>Throws when <paramref name="description"/> mixes the CPU's usages in a way WebGPU doesn't allow.</summary>
    public static void CheckMade(in BufferDescription description)
    {
        var usage = description.Usage;
        if (usage.HasFlag(BufferUsage.CpuWrites) && usage.HasFlag(BufferUsage.CopyDestination))
        {
            throw new ArgumentException(
                "A buffer the CPU writes in place is not also copied into: make it with BufferUsage.CpuWrites or BufferUsage.CopyDestination.",
                nameof(description));
        }

        if (usage.HasFlag(BufferUsage.CpuReads) && usage != (BufferUsage.CpuReads | BufferUsage.CopyDestination))
        {
            throw new ArgumentException(
                "A buffer the CPU reads is made with BufferUsage.CpuReads | BufferUsage.CopyDestination and nothing else, as WebGPU asks: copy into it from the buffer the GPU uses.",
                nameof(description));
        }
    }

    /// <summary>Throws when <paramref name="length"/> bytes at <paramref name="offset"/> can't be written into a buffer of <paramref name="size"/> made with <paramref name="usage"/>.</summary>
    public static void CheckWrite(BufferUsage usage, long size, long offset, int length)
    {
        if (!usage.HasFlag(BufferUsage.CopyDestination))
        {
            throw new ArgumentException("A buffer is written only when it is made with BufferUsage.CopyDestination.", "buffer");
        }

        if (offset % 4 != 0 || length % 4 != 0)
        {
            throw new ArgumentException(
                $"A buffer is written in whole 4-byte words, as WebGPU asks, but {length} bytes at {offset} were given.", nameof(offset));
        }

        if (offset < 0 || offset + length > size)
        {
            throw new ArgumentException($"{length} bytes at {offset} run past the end of a buffer of {size}.", "bytes");
        }
    }

    /// <summary>
    /// The bytes a row of <paramref name="width"/> texels of <paramref name="format"/> takes in a copy into a buffer,
    /// counted in blocks for a block-compressed format, throwing when that is more than <paramref name="bytesPerRow"/>.
    /// </summary>
    public static int CheckRow(GpuFormat format, int width, int bytesPerRow)
    {
        int rowBytes = GpuFormats.Size(format, width, GpuFormats.BlockRows(format));
        if (rowBytes > bytesPerRow)
        {
            throw new ArgumentException($"A row of {width} texels of {format} takes {rowBytes} bytes, more than the {bytesPerRow} a row is given.", "words");
        }

        return rowBytes;
    }

    /// <summary>Throws when <paramref name="length"/> bytes can't be read back from a buffer of <paramref name="size"/> made with <paramref name="usage"/>.</summary>
    public static void CheckRead(BufferUsage usage, long size, int length)
    {
        if (!usage.HasFlag(BufferUsage.CpuReads))
        {
            throw new ArgumentException("A buffer is read back only when it is made with BufferUsage.CpuReads.", "buffer");
        }

        if (length > size)
        {
            throw new ArgumentException($"{length} bytes were asked for from a buffer of {size}.", "bytes");
        }
    }
}
