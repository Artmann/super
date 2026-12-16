using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// The command lists the queue records into. Each frame slot has its own allocators, so a slot's memory is reused only
/// once its frame is done, and one-off work has allocators and lists of its own, so it can be submitted while a frame
/// records. Writes go in a list of their own, recorded when the work is submitted and run just ahead of it.
/// </summary>
internal sealed unsafe class D3D12Lists : IDisposable
{
    private sealed class Native(ComPtr<ID3D12Device> device, ComPtr<ID3D12GraphicsCommandList> list, ComPtr<ID3D12CommandAllocator>[] allocators)
    {
        public ComPtr<ID3D12GraphicsCommandList> List { get; } = list;

        // One per frame slot, then one for one-off work.
        public ComPtr<ID3D12CommandAllocator>[] Allocators { get; } = allocators;

        public D3D12ListState State { get; } = new(device);

        public void Dispose()
        {
            State.Dispose();
            List.Dispose();
            foreach (var allocator in Allocators)
            {
                allocator.Dispose();
            }
        }
    }

    private readonly D3D12Resources _resources;
    private readonly (Native Frame, Native Now, Native Writes) _native;
    private readonly CommandList _frame = new();
    private readonly CommandList _now = new();

    public D3D12Lists(ComPtr<ID3D12Device> device, D3D12Resources resources, int slots)
    {
        _resources = resources;
        _native = (Make(device, slots), Make(device, slots), Make(device, slots));
    }

    /// <summary>The frame's list, opened on <paramref name="slot"/>'s allocator, whose last frame must be done.</summary>
    public CommandList BeginFrame(int slot) => Begin(_frame, _native.Frame, slot);

    /// <summary>The frame's list, as <see cref="BeginFrame"/> opened it.</summary>
    public CommandList Frame => _frame;

    /// <summary>The list for one-off work, opened; the work before it must be done.</summary>
    public CommandList BeginNow() => Begin(_now, _native.Now, _native.Now.Allocators.Length - 1);

    /// <summary>
    /// The native list <paramref name="list"/> records into, with what it recorded so far played into it and taken out
    /// of it, for the swapchain to add its barriers and copies after.
    /// </summary>
    public ComPtr<ID3D12GraphicsCommandList> Played(CommandList list)
    {
        var native = NativeOf(list);
        D3D12Player.Play(list.Words, native.List, _resources, native.State);
        list.Reset();
        return native.List;
    }

    /// <summary>The native list <paramref name="list"/> records into, played to the end, its buffers back to common, and closed.</summary>
    public ComPtr<ID3D12GraphicsCommandList> Close(CommandList list)
    {
        var native = NativeOf(list);
        Played(list);
        native.State.Settle(native.List);
        D3D12Errors.Check(native.List.Close(), "close a command list");
        return native.List;
    }

    /// <summary>
    /// The waiting writes recorded into the writes list, on <paramref name="slot"/>'s allocator or, for -1, one-off
    /// work's, and closed; whatever last used that allocator must be done.
    /// </summary>
    public ComPtr<ID3D12GraphicsCommandList> Writes(int slot)
    {
        var native = _native.Writes;
        Open(native, slot < 0 ? native.Allocators.Length - 1 : slot);
        _resources.Writes.Record(native.List, native.State);
        native.State.Settle(native.List);
        D3D12Errors.Check(native.List.Close(), "close a command list");
        return native.List;
    }

    /// <summary>The timestamps <paramref name="list"/> wrote, for its submit to tag.</summary>
    public List<(int Set, int Index)> Stamps(CommandList list) => NativeOf(list).State.Stamps;

    public void Dispose()
    {
        _native.Frame.Dispose();
        _native.Now.Dispose();
        _native.Writes.Dispose();
    }

    private Native NativeOf(CommandList list) => ReferenceEquals(list, _now) ? _native.Now : _native.Frame;

    private static Native Make(ComPtr<ID3D12Device> device, int slots)
    {
        var allocators = new ComPtr<ID3D12CommandAllocator>[slots + 1];
        for (int i = 0; i < allocators.Length; i++)
        {
            D3D12Errors.Check(device.CreateCommandAllocator(CommandListType.Direct, out allocators[i]), "make a command allocator");
        }

        D3D12Errors.Check(device.CreateCommandList(0, CommandListType.Direct, allocators[0], default(ComPtr<ID3D12PipelineState>),
            out ComPtr<ID3D12GraphicsCommandList> list), "make a command list");
        D3D12Errors.Check(list.Close(), "close a command list");
        return new Native(device, list, allocators);
    }

    private CommandList Begin(CommandList list, Native native, int allocator)
    {
        Open(native, allocator);
        list.Reset();
        return list;
    }

    // Opens the list on the allocator, with the heaps shaders see bound, as a list must before it sets a table.
    private void Open(Native native, int allocator)
    {
        D3D12Errors.Check(native.Allocators[allocator].Reset(), "reset a command allocator");
        D3D12Errors.Check(native.List.Reset(native.Allocators[allocator], default(ComPtr<ID3D12PipelineState>)), "reset a command list");
        _resources.Heaps.Bind(native.List);
        native.State.Forget(allocator);
    }
}
