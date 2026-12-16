using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// What one command list has done to resources so far. A buffer in the GPU's own memory starts each list in the common
/// state, as Direct3D 12 decays buffers there after every submit, and is moved explicitly to what each command needs,
/// then back to common when the list closes. A second copy into a buffer goes through common, so it lands after the
/// first. Buffers in upload and readback heaps never move. Textures move from where they rest and back within each
/// command, so they need nothing here.
/// </summary>
internal sealed unsafe class D3D12ListState(ComPtr<ID3D12Device> device) : IDisposable
{
    private readonly Dictionary<int, (ComPtr<ID3D12Resource> Resource, ResourceStates State)> _buffers = [];

    /// <summary>Where the list copies indirect draws' arguments.</summary>
    public D3D12Scratch Scratch { get; } = new(device);

    /// <summary>
    /// The storage images the next draw or dispatch moved from where they rest, and the state each was moved to, which
    /// they go back from once it is made.
    /// </summary>
    public List<(D3D12View View, D3D12Texture Texture, ResourceStates State)> Lent { get; } = [];

    /// <summary>The timestamps the list wrote, which its submit tags with its fence value.</summary>
    public List<(int Set, int Index)> Stamps { get; } = [];

    /// <summary>
    /// The views of textures the render pass being played draws to, and the state each was moved to, which they go back
    /// where they rest from when it ends.
    /// </summary>
    public List<(D3D12View View, ResourceStates State)> Drawn { get; } = [];

    /// <summary>The pipeline, groups, constants and vertex buffers set for the draws to come.</summary>
    public D3D12DrawState Draw { get; } = new();

    /// <summary>Moves buffer <paramref name="id"/> to <paramref name="state"/> for the next command.</summary>
    public void Use(ComPtr<ID3D12GraphicsCommandList> native, int id, D3D12Buffer buffer, ResourceStates state)
    {
        if (buffer.Fixed)
        {
            return;
        }

        var now = _buffers.TryGetValue(id, out var used) ? used.State : ResourceStates.Common;
        if (now == state && state != ResourceStates.CopyDest)
        {
            return;
        }

        if (now == state)
        {
            Move(native, buffer.Resource, uint.MaxValue, now, ResourceStates.Common);
            now = ResourceStates.Common;
        }

        Move(native, buffer.Resource, uint.MaxValue, now, state);
        _buffers[id] = (buffer.Resource, state);
    }

    /// <summary>Moves every buffer the list used back to common, ahead of closing it, and forgets what it did.</summary>
    public void Settle(ComPtr<ID3D12GraphicsCommandList> native)
    {
        foreach (var (resource, state) in _buffers.Values)
        {
            if (state != ResourceStates.Common)
            {
                Move(native, resource, uint.MaxValue, state, ResourceStates.Common);
            }
        }

        Scratch.Settle(native);
        _buffers.Clear();
        Drawn.Clear();
    }

    /// <summary>
    /// Forgets what the list did, as it is opened again on <paramref name="allocator"/>, in case a failure left it
    /// unsettled.
    /// </summary>
    public void Forget(int allocator)
    {
        _buffers.Clear();
        Drawn.Clear();
        Lent.Clear();
        Stamps.Clear();
        Draw.Clear();
        Scratch.Open(allocator);
    }

    public void Dispose() => Scratch.Dispose();

    /// <summary>A transition barrier of <paramref name="subresource"/> of <paramref name="resource"/>, or of all of it for <see cref="uint.MaxValue"/>.</summary>
    public static void Move(ComPtr<ID3D12GraphicsCommandList> native, ComPtr<ID3D12Resource> resource, uint subresource,
        ResourceStates before, ResourceStates after)
    {
        var barrier = new ResourceBarrier { Type = ResourceBarrierType.Transition };
        barrier.Anonymous.Transition = new ResourceTransitionBarrier(resource, subresource, before, after);
        native.ResourceBarrier(1, &barrier);
    }
}
