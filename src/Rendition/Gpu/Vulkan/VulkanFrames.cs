using Rendition.Vulkan;
using Silk.NET.Vulkan;
using Semaphore = Silk.NET.Vulkan.Semaphore;

namespace Rendition.Gpu.Vulkan;

/// <summary>
/// The frames in flight, a slot each: the command pool a frame records from, its two command buffers, the layer's
/// writes and the frame's own, and the fence its submit signals. WebGPU keeps all of this out of sight: a frame there
/// is a command list handed to <c>queue.submit</c>, and the browser paces the frames. A slot is made the first time it
/// is used.
/// </summary>
internal sealed unsafe class VulkanFrames(VulkanContext context, VulkanBridge bridge) : IDisposable
{
    private readonly List<Slot> _slots = [];

    // The frame's commands, and the command buffer they play into while a frame is recorded.
    private readonly CommandList _list = new();
    private CommandBuffer _recording;

    private readonly record struct Slot(CommandPool Pool, CommandBuffer Writes, CommandBuffer Frame, Fence Done);

    /// <summary>
    /// Waits until the frame last submitted into <paramref name="slot"/> has run, which ends the reads asked for while
    /// it was recorded. A slot nothing was submitted into has nothing to wait for.
    /// </summary>
    public void Wait(int slot)
    {
        if (slot >= _slots.Count)
        {
            return;
        }

        var fence = _slots[slot].Done;
        context.Api.WaitForFences(context.Device, 1, &fence, true, ulong.MaxValue).Check();
        bridge.Finished(slot);
    }

    /// <summary>
    /// Begins the frame in <paramref name="slot"/>, after <see cref="Wait"/>, and returns the command list it records
    /// into. The writes made before it go first, into the command buffer submitted ahead of it, so what it records may
    /// count on them; their staging buffers go to <paramref name="retire"/>, to be disposed once the frame has run.
    /// </summary>
    public CommandList Begin(int slot, List<IDisposable> retire)
    {
        while (_slots.Count <= slot)
        {
            _slots.Add(Create());
        }

        var (pool, writes, frame, done) = _slots[slot];
        var api = context.Api;
        api.ResetFences(context.Device, 1, &done).Check();
        api.ResetCommandPool(context.Device, pool, 0).Check();
        var beginInfo = new CommandBufferBeginInfo
        {
            SType = StructureType.CommandBufferBeginInfo,
            Flags = CommandBufferUsageFlags.OneTimeSubmitBit,
        };
        api.BeginCommandBuffer(writes, &beginInfo).Check();
        api.BeginCommandBuffer(frame, &beginInfo).Check();
        bridge.RecordWrites(writes, retire);
        _list.Reset();
        _recording = frame;
        return _list;
    }

    /// <summary>
    /// For work the layer can't record yet: plays what <paramref name="list"/>, the frame's list, holds so far into the
    /// frame's command buffer, empties it, and returns that buffer, so what is recorded into the buffer next lands at
    /// its place in the list. Call it between passes, never inside one.
    /// </summary>
    public CommandBuffer Native(CommandList list)
    {
        if (list != _list || _recording.Handle == 0)
        {
            throw new InvalidOperationException("Native was given a list that is not the frame being recorded.");
        }

        bridge.Play(list, _recording);
        list.Reset();
        return _recording;
    }

    /// <summary>
    /// Lends the frame's list to work recorded outside a frame into <paramref name="cmd"/>, so what <paramref name="record"/>
    /// puts on it, and what it records through <see cref="Native"/>, lands in <paramref name="cmd"/> in order. Never while a
    /// frame is being recorded.
    /// </summary>
    public void RecordInto(CommandBuffer cmd, Action<CommandList> record)
    {
        if (_recording.Handle != 0)
        {
            throw new InvalidOperationException("A frame is being recorded, so its list can't be lent.");
        }

        _list.Reset();
        _recording = cmd;
        try
        {
            record(_list);
            Native(_list);
        }
        finally
        {
            _recording = default;
            _list.Reset();
        }
    }

    /// <summary>
    /// Ends the frame in <paramref name="slot"/> and submits it once the window's image is there,
    /// <paramref name="surface"/>'s first semaphore, signalling its second once every command has run. The writes made
    /// while it was recorded join those made before, ahead of it.
    /// </summary>
    public void Submit(int slot, List<IDisposable> retire, (Semaphore ImageAvailable, Semaphore RenderFinished) surface)
    {
        Native(_list);
        _recording = default;
        var (_, writes, frame, done) = _slots[slot];
        bridge.RecordWrites(writes, retire);
        context.Api.EndCommandBuffer(writes).Check();
        context.Api.EndCommandBuffer(frame).Check();

        var waitInfo = new SemaphoreSubmitInfo
        {
            SType = StructureType.SemaphoreSubmitInfo,
            Semaphore = surface.ImageAvailable,
            StageMask = PipelineStageFlags2.ColorAttachmentOutputBit,
        };
        // Presenting waits for every command, so it comes after the last change of the image's layout too, which the
        // frame's colour output alone doesn't cover, and after the copy of a capture.
        var signalInfo = new SemaphoreSubmitInfo
        {
            SType = StructureType.SemaphoreSubmitInfo,
            Semaphore = surface.RenderFinished,
            StageMask = PipelineStageFlags2.AllCommandsBit,
        };
        // A frame drawn into a texture has no semaphores: nothing hands it an image, and nothing presents it.
        uint semaphores = surface.ImageAvailable.Handle == 0 ? 0u : 1u;
        var commandInfos = stackalloc CommandBufferSubmitInfo[2];
        commandInfos[0] = new CommandBufferSubmitInfo { SType = StructureType.CommandBufferSubmitInfo, CommandBuffer = writes };
        commandInfos[1] = new CommandBufferSubmitInfo { SType = StructureType.CommandBufferSubmitInfo, CommandBuffer = frame };
        var submit = new SubmitInfo2
        {
            SType = StructureType.SubmitInfo2,
            WaitSemaphoreInfoCount = semaphores,
            PWaitSemaphoreInfos = &waitInfo,
            CommandBufferInfoCount = 2,
            PCommandBufferInfos = commandInfos,
            SignalSemaphoreInfoCount = semaphores,
            PSignalSemaphoreInfos = &signalInfo,
        };
        context.Api.QueueSubmit2(context.Queue, 1, &submit, done).Check();
        bridge.Submitted(slot, done);
    }

    public void Dispose()
    {
        foreach (var (pool, _, _, done) in _slots)
        {
            context.Api.DestroyFence(context.Device, done, null);
            context.Api.DestroyCommandPool(context.Device, pool, null);
        }

        _slots.Clear();
    }

    private Slot Create()
    {
        var api = context.Api;
        var poolInfo = new CommandPoolCreateInfo
        {
            SType = StructureType.CommandPoolCreateInfo,
            Flags = CommandPoolCreateFlags.TransientBit,
            QueueFamilyIndex = context.QueueFamily,
        };
        api.CreateCommandPool(context.Device, &poolInfo, null, out var pool).Check();

        var allocInfo = new CommandBufferAllocateInfo
        {
            SType = StructureType.CommandBufferAllocateInfo,
            CommandPool = pool,
            Level = CommandBufferLevel.Primary,
            CommandBufferCount = 2,
        };
        var buffers = stackalloc CommandBuffer[2];
        api.AllocateCommandBuffers(context.Device, &allocInfo, buffers).Check();

        // Made signalled, though Wait skips a slot never begun, so a fence is always reset before its submit.
        var fenceInfo = new FenceCreateInfo { SType = StructureType.FenceCreateInfo, Flags = FenceCreateFlags.SignaledBit };
        api.CreateFence(context.Device, &fenceInfo, null, out var done).Check();
        return new Slot(pool, buffers[1], buffers[0], done);
    }
}
