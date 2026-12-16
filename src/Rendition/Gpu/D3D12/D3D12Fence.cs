using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// The queue's one fence, which counts up with each submit. What a submit used is tagged with the value it signals, so
/// reads, upload pages and timestamps can each ask whether their own submit is done without waiting.
/// </summary>
internal sealed unsafe class D3D12Fence : IDisposable
{
    private readonly ComPtr<ID3D12Fence> _fence;

    public D3D12Fence(ComPtr<ID3D12Device> device) =>
        D3D12Errors.Check(device.CreateFence(0, FenceFlags.None, out _fence), "make the queue's fence");

    /// <summary>The value the next submit signals.</summary>
    public ulong Next => Last + 1;

    /// <summary>The value the last submit signalled.</summary>
    public ulong Last { get; private set; }

    /// <summary>Signals the next value on <paramref name="queue"/>, after what was submitted to it, and returns it.</summary>
    public ulong Signal(ComPtr<ID3D12CommandQueue> queue)
    {
        D3D12Errors.Check(queue.Signal(_fence, Next), "signal the queue's fence");
        return ++Last;
    }

    /// <summary>Whether the GPU has reached <paramref name="value"/>, asked without waiting.</summary>
    public bool Done(ulong value) => _fence.GetCompletedValue() >= value;

    /// <summary>Waits until the GPU reaches <paramref name="value"/>. With no event to set, the fence blocks the call.</summary>
    public void Wait(ulong value)
    {
        if (!Done(value))
        {
            D3D12Errors.Check(_fence.SetEventOnCompletion(value, null), "wait for the GPU");
        }
    }

    public void Dispose() => _fence.Dispose();
}
