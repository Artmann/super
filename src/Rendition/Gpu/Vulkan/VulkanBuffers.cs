using Rendition.Vulkan;
using Silk.NET.Vulkan;

namespace Rendition.Gpu.Vulkan;

/// <summary>
/// The buffers the layer made, and the writes into them waiting for the next recording, each with its bytes in a
/// staging block from a <see cref="StagingPool"/>, which it frees with itself. A made buffer goes into the same table as adopted ones, so bind groups and the player find
/// both by id.
/// </summary>
internal sealed unsafe class VulkanBuffers(VulkanContext context, IdTable<AdoptedBuffer> table, StagingPool staging) : IDisposable
{
    /// <summary>
    /// The buffers the CPU writes in place. When validation is on, the CPU writes copies of its own and only marked
    /// bytes reach the GPU, as on the web.
    /// </summary>
    public VulkanMapped Mapped { get; } = new(context.Validation is not null);

    private readonly record struct Made(GpuBuffer Buffer, BufferUsage Usage);

    private readonly record struct Pending(int Id, StagingBlock Staging, ulong Offset, ulong Length);

    private readonly Dictionary<int, Made> _made = [];
    private readonly List<Pending> _pending = [];
    // The buffers written so far in the recording being made.
    private readonly HashSet<int> _written = [];

    /// <summary>How many writes wait for the next recording.</summary>
    public int Count => _pending.Count;

    /// <summary>A buffer in the GPU's own memory, with <paramref name="extra"/> usage for Vulkan-only code such as tracing.</summary>
    public BufferId Create(in BufferDescription description, BufferUsageFlags extra = 0)
    {
        bool cpuWrites = description.Usage.HasFlag(BufferUsage.CpuWrites);
        if (cpuWrites && description.Usage.HasFlag(BufferUsage.CopyDestination))
        {
            throw new ArgumentException(
                "A buffer the CPU writes in place is not also copied into: make it with BufferUsage.CpuWrites or BufferUsage.CopyDestination.",
                nameof(description));
        }

        bool cpuReads = description.Usage.HasFlag(BufferUsage.CpuReads);
        if (cpuReads && description.Usage != (BufferUsage.CpuReads | BufferUsage.CopyDestination))
        {
            throw new ArgumentException(
                "A buffer the CPU reads is made with BufferUsage.CpuReads | BufferUsage.CopyDestination and nothing else, as WebGPU asks: copy into it from the buffer the GPU uses.",
                nameof(description));
        }

        var buffer = cpuWrites || cpuReads
            ? GpuBuffer.CreateHostVisible(context, (ulong)description.Size, VulkanFormats.UsageOf(description.Usage) | extra)
            : new GpuBuffer(context, (ulong)description.Size, VulkanFormats.UsageOf(description.Usage) | extra, MemoryPropertyFlags.DeviceLocalBit);
        int id = table.Add(new AdoptedBuffer(buffer.Handle, description.Size));
        _made[id] = new Made(buffer, description.Usage);
        if (cpuWrites)
        {
            Mapped.Add(id, buffer);
        }

        return new BufferId(id);
    }

    /// <summary>The Vulkan buffer behind a made id, for code that only runs on Vulkan.</summary>
    public GpuBuffer BufferOf(BufferId buffer) => MadeOf(buffer).Buffer;

    /// <summary>The reads asked for and not yet taken.</summary>
    public VulkanReads Reads { get; } = new(fence => context.Api.GetFenceStatus(context.Device, fence) == Result.Success);

    /// <inheritdoc cref="GpuDevice.Read(BufferId, Span{byte})"/>
    public bool Read(BufferId buffer, Span<byte> bytes)
    {
        var made = MadeOf(buffer);
        if (!made.Usage.HasFlag(BufferUsage.CpuReads))
        {
            throw new ArgumentException("A buffer is read back only when it is made with BufferUsage.CpuReads.", nameof(buffer));
        }

        if ((ulong)bytes.Length > made.Buffer.Size)
        {
            throw new ArgumentException($"{bytes.Length} bytes were asked for from a buffer of {made.Buffer.Size}.", nameof(bytes));
        }

        if (!Reads.Take(buffer.Value))
        {
            return false;
        }

        new ReadOnlySpan<byte>(made.Buffer.Mapped, bytes.Length).CopyTo(bytes);
        return true;
    }

    /// <summary>Waits for the GPU to finish everything, then ends every read. Only for between frames.</summary>
    public void FinishReads()
    {
        if (!Reads.Waiting)
        {
            return;
        }

        context.WaitIdle();
        Reads.FinishAll();
    }

    /// <inheritdoc cref="GpuDevice.WriteBuffer"/>
    public void Write(BufferId buffer, long offset, ReadOnlySpan<byte> bytes)
    {
        var made = MadeOf(buffer);
        if (!made.Usage.HasFlag(BufferUsage.CopyDestination))
        {
            throw new ArgumentException("A buffer is written only when it is made with BufferUsage.CopyDestination.", nameof(buffer));
        }

        Reads.CheckCopy(buffer.Value);
        if (offset % 4 != 0 || bytes.Length % 4 != 0)
        {
            throw new ArgumentException(
                $"A buffer is written in whole 4-byte words, as WebGPU asks, but {bytes.Length} bytes at {offset} were given.", nameof(offset));
        }

        if (offset < 0 || offset + bytes.Length > (long)made.Buffer.Size)
        {
            throw new ArgumentException($"{bytes.Length} bytes at {offset} run past the end of a buffer of {made.Buffer.Size}.", nameof(bytes));
        }

        if (bytes.Length == 0)
        {
            return;
        }

        var block = staging.Take((ulong)bytes.Length);
        bytes.CopyTo(new Span<byte>(block.Buffer.Mapped, bytes.Length));
        _pending.Add(new Pending(buffer.Value, block, (ulong)offset, (ulong)bytes.Length));
    }

    /// <summary>Whether a write into <paramref name="buffer"/> waits for the next recording.</summary>
    public bool Writing(BufferId buffer) => _pending.Exists(pending => pending.Id == buffer.Value);

    /// <summary>Frees the buffer at once, and drops what waits to be written into it.</summary>
    public void Destroy(BufferId buffer)
    {
        var made = MadeOf(buffer);
        Drop(buffer);
        Reads.Remove(buffer.Value);
        Mapped.Remove(buffer.Value);
        _made.Remove(buffer.Value);
        table.Remove(buffer.Value);
        made.Buffer.Dispose();
    }

    /// <summary>
    /// Records every waiting write, in the order they were asked for, between barriers against what reads buffers,
    /// and hands the staging blocks to <paramref name="retire"/>, which disposes them, back to the pool, once
    /// the command buffer has run.
    /// </summary>
    public void Record(CommandBuffer cmd, List<IDisposable> retire)
    {
        Mapped.Send();
        if (_pending.Count == 0)
        {
            return;
        }

        var users = Users();
        // A write may land in a buffer the frames before read or wrote, so it waits for that work, and the writes
        // before it are made visible.
        context.Api.MemoryBarrier(cmd, (users.Stage, Writes), Copying);
        _written.Clear();
        foreach (var pending in _pending)
        {
            if (!_written.Add(pending.Id))
            {
                // A second write into the same buffer may overlap the first, and must land after it, as WebGPU's do.
                context.Api.MemoryBarrier(cmd, Copying, Copying);
            }

            var region = new BufferCopy(0, pending.Offset, pending.Length);
            context.Api.CmdCopyBuffer(cmd, pending.Staging.Buffer.Handle, _made[pending.Id].Buffer.Handle, 1, &region);
            retire.Add(pending.Staging);
        }

        context.Api.MemoryBarrier(cmd, Copying, (users.Stage, users.Access | Writes));
        _pending.Clear();
    }

    /// <summary>Runs every waiting write now, and waits for them.</summary>
    public void Flush()
    {
        Mapped.Send();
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
        _pending.ForEach(pending => pending.Staging.Dispose());
        _pending.Clear();
        staging.Dispose();
        Mapped.Dispose();
        foreach (var made in _made.Values)
        {
            made.Buffer.Dispose();
        }

        _made.Clear();
    }

    private Made MadeOf(BufferId buffer) =>
        _made.TryGetValue(buffer.Value, out var made) ? made : throw new ArgumentException($"Buffer {buffer.Value} was not made by the layer.", nameof(buffer));

    /// <summary>Drops the writes waiting for <paramref name="buffer"/>, which keeps what it held.</summary>
    public void Drop(BufferId buffer)
    {
        for (int i = _pending.Count - 1; i >= 0; i--)
        {
            if (_pending[i].Id == buffer.Value)
            {
                // Nothing has read the staging buffer yet, so it can go at once.
                _pending[i].Staging.Dispose();
                _pending.RemoveAt(i);
            }
        }
    }

    // Everything that uses a buffer, and how it reads it. Where the device can trace, a mesh's bytes are also read by
    // the build of its acceleration structure, and by tracing shaders through their buffer addresses.
    private (PipelineStageFlags2 Stage, AccessFlags2 Access) Users()
    {
        var stages = PipelineStageFlags2.VertexInputBit | PipelineStageFlags2.DrawIndirectBit | PipelineStageFlags2.VertexShaderBit
            | PipelineStageFlags2.FragmentShaderBit | PipelineStageFlags2.ComputeShaderBit | PipelineStageFlags2.CopyBit
            | PipelineStageFlags2.ClearBit;
        if (context.CanTrace)
        {
            stages |= PipelineStageFlags2.AccelerationStructureBuildBitKhr | RayTracing.TraceStages;
        }

        return (stages, AccessFlags2.VertexAttributeReadBit | AccessFlags2.IndexReadBit | AccessFlags2.IndirectCommandReadBit
            | AccessFlags2.UniformReadBit | AccessFlags2.ShaderReadBit | AccessFlags2.ShaderStorageReadBit | AccessFlags2.TransferReadBit);
    }

    private static readonly (PipelineStageFlags2 Stage, AccessFlags2 Access) Copying = (PipelineStageFlags2.CopyBit, AccessFlags2.TransferWriteBit);

    // How the GPU writes a buffer: from shaders, and by copies and clears.
    private const AccessFlags2 Writes = AccessFlags2.ShaderStorageWriteBit | AccessFlags2.TransferWriteBit;
}
