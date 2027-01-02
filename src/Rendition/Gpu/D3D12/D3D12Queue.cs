using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// The direct queue frames and one-off work go to. One fence counts up with each submit, and each frame slot keeps the
/// value its last frame signalled, so waiting for a slot waits for exactly that frame. A submit first copies what the
/// CPU marked into the mapped buffers, then runs the waiting writes, then the work.
/// </summary>
internal sealed unsafe class D3D12Queue : GpuQueue, IDisposable
{
    private readonly ComPtr<ID3D12CommandQueue> _queue;
    private readonly D3D12Fence _fence;
    private readonly D3D12Resources _resources;
    private readonly ulong[] _slotDone;
    private readonly D3D12Lists _lists;

    public D3D12Queue(ComPtr<ID3D12Device> device, D3D12Fence fence, D3D12Resources resources, int slots)
    {
        var desc = new CommandQueueDesc { Type = CommandListType.Direct };
        D3D12Errors.Check(device.CreateCommandQueue(&desc, out _queue), "make the queue");
        ulong frequency = 0;
        D3D12Errors.Check(_queue.GetTimestampFrequency(&frequency), "read the GPU's clock");
        resources.Queries.Frequency = frequency;
        (_fence, _resources) = (fence, resources);
        _slotDone = new ulong[slots];
        _lists = new D3D12Lists(device, resources, slots);
    }

    /// <summary>The queue the swapchain presents from.</summary>
    public ComPtr<ID3D12CommandQueue> Native => _queue;

    public override void WaitIdle() => _fence.Wait(_fence.Signal(_queue));

    public override void SubmitNow(Action<CommandList> record)
    {
        var list = _lists.BeginNow();
        // The reads a frame being recorded asked for wait for the frame's submit, which copies into their buffers.
        _resources.Buffers.Reads.Hold();
        try
        {
            record(list);
            Submit(list, -1);
        }
        finally
        {
            _resources.Buffers.Reads.Release();
        }

        WaitIdle();
    }

    public override void Flush()
    {
        _resources.Buffers.Mapped.Send();
        if (_resources.Writes.Count > 0)
        {
            SubmitNow(_ => { });
        }
    }

    public override void DropWrites(TextureId texture) => _resources.Writes.Drop(_resources.Textures.Table[texture.Value]);

    public override void DropWrites(BufferId buffer) => _resources.Writes.Drop(buffer.Value);

    public override void WaitFrame(int slot)
    {
        _fence.Wait(_slotDone[slot]);
        _resources.Buffers.Reads.Finished(slot);
    }

    public override CommandList BeginFrame(int slot, List<IDisposable> retire) => _lists.BeginFrame(slot);

    public override void SubmitFrame(int slot, List<IDisposable> retire, GpuSurface surface) =>
        _slotDone[slot] = Submit(_lists.Frame, slot);

    /// <inheritdoc cref="D3D12Lists.Played"/>
    public ComPtr<ID3D12GraphicsCommandList> Played(CommandList list) => _lists.Played(list);

    public void Dispose()
    {
        _lists.Dispose();
        _fence.Dispose();
        _queue.Dispose();
    }

    // Lands the CPU's marked bytes and the waiting writes, then plays what is left of the list, closes it and submits it,
    // then signals the fence after it and tags the reads and timestamps it covers with the value.
    private ulong Submit(CommandList list, int slot)
    {
        _resources.Buffers.Mapped.Send();
        _resources.Writes.Trim();
        if (_resources.Writes.Count > 0)
        {
            Execute(_lists.Writes(slot));
        }

        Execute(_lists.Close(list));
        ulong value = _fence.Signal(_queue);
        _resources.Buffers.Reads.Submitted(slot, value);
        _resources.Queries.Submitted(_lists.Stamps(list), value);
        return value;
    }

    private void Execute(ComPtr<ID3D12GraphicsCommandList> native)
    {
        var lists = (ID3D12CommandList*)native.Handle;
        _queue.ExecuteCommandLists(1, &lists);
    }
}
