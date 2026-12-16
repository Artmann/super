using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// The direct queue frames and one-off work go to. One fence counts up with each submit, and each frame slot keeps the
/// value its last frame signalled, so waiting for a slot waits for exactly that frame.
/// </summary>
internal sealed unsafe class D3D12Queue : GpuQueue, IDisposable
{
    private readonly ComPtr<ID3D12CommandQueue> _queue;
    private readonly ComPtr<ID3D12Fence> _fence;
    private readonly ulong[] _slotDone;
    private readonly D3D12Lists _lists;
    private ulong _signalled;

    public D3D12Queue(ComPtr<ID3D12Device> device, IdTable<D3D12View> views, int slots)
    {
        var desc = new CommandQueueDesc { Type = CommandListType.Direct };
        D3D12Errors.Check(device.CreateCommandQueue(&desc, out _queue), "make the queue");
        D3D12Errors.Check(device.CreateFence(0, FenceFlags.None, out _fence), "make the queue's fence");
        _slotDone = new ulong[slots];
        _lists = new D3D12Lists(device, views, slots);
    }

    /// <summary>The queue the swapchain presents from.</summary>
    public ComPtr<ID3D12CommandQueue> Native => _queue;

    public override void WaitIdle() => Wait(Signal());

    public override void SubmitNow(Action<CommandList> record)
    {
        var list = _lists.BeginNow();
        record(list);
        Submit(list);
        WaitIdle();
    }

    // No writes are queued yet: the backend can't write textures or buffers, so there is nothing to land or drop.
    public override void Flush()
    {
    }

    public override void DropWrites(TextureId texture)
    {
    }

    public override void DropWrites(BufferId buffer)
    {
    }

    public override void WaitFrame(int slot) => Wait(_slotDone[slot]);

    public override CommandList BeginFrame(int slot, List<IDisposable> retire) => _lists.BeginFrame(slot);

    public override void SubmitFrame(int slot, List<IDisposable> retire, GpuSurface surface)
    {
        Submit(_lists.Frame);
        _slotDone[slot] = _signalled;
    }

    /// <inheritdoc cref="D3D12Lists.Played"/>
    public ComPtr<ID3D12GraphicsCommandList> Played(CommandList list) => _lists.Played(list);

    public void Dispose()
    {
        _lists.Dispose();
        _fence.Dispose();
        _queue.Dispose();
    }

    // Plays what is left of the list, closes the native list and submits it, then signals the fence after it.
    private void Submit(CommandList list)
    {
        var native = _lists.Played(list);
        D3D12Errors.Check(native.Close(), "close a command list");
        var lists = (ID3D12CommandList*)native.Handle;
        _queue.ExecuteCommandLists(1, &lists);
        Signal();
    }

    private ulong Signal()
    {
        _signalled++;
        D3D12Errors.Check(_queue.Signal(_fence, _signalled), "signal the queue's fence");
        return _signalled;
    }

    // With no event to set, the fence blocks the call until the GPU reaches the value.
    private void Wait(ulong value)
    {
        if (_fence.GetCompletedValue() < value)
        {
            D3D12Errors.Check(_fence.SetEventOnCompletion(value, null), "wait for the GPU");
        }
    }
}
