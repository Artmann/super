using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// The command lists the queue records into. Each frame slot has its own allocator, so a slot's memory is reused only
/// once its frame is done, and one-off work has an allocator and list of its own, so it can be submitted while a frame
/// records.
/// </summary>
internal sealed unsafe class D3D12Lists : IDisposable
{
    private readonly IdTable<D3D12View> _views;
    private readonly ComPtr<ID3D12CommandAllocator>[] _allocators;
    private readonly ComPtr<ID3D12CommandAllocator> _nowAllocator;
    private readonly (ComPtr<ID3D12GraphicsCommandList> Frame, ComPtr<ID3D12GraphicsCommandList> Now) _native;
    private readonly CommandList _frame = new();
    private readonly CommandList _now = new();

    public D3D12Lists(ComPtr<ID3D12Device> device, IdTable<D3D12View> views, int slots)
    {
        _views = views;
        _allocators = new ComPtr<ID3D12CommandAllocator>[slots];
        for (int i = 0; i < slots; i++)
        {
            D3D12Errors.Check(device.CreateCommandAllocator(CommandListType.Direct, out _allocators[i]), "make a command allocator");
        }

        D3D12Errors.Check(device.CreateCommandAllocator(CommandListType.Direct, out _nowAllocator), "make a command allocator");
        _native = (MakeList(device, _allocators[0]), MakeList(device, _nowAllocator));
    }

    /// <summary>The frame's list, opened on <paramref name="slot"/>'s allocator, whose last frame must be done.</summary>
    public CommandList BeginFrame(int slot) => Begin(_frame, _native.Frame, _allocators[slot]);

    /// <summary>The frame's list, as <see cref="BeginFrame"/> opened it.</summary>
    public CommandList Frame => _frame;

    /// <summary>The list for one-off work, opened; the work before it must be done.</summary>
    public CommandList BeginNow() => Begin(_now, _native.Now, _nowAllocator);

    /// <summary>
    /// The native list <paramref name="list"/> records into, with what it recorded so far played into it and taken out
    /// of it, for the swapchain to add its barriers and copies after.
    /// </summary>
    public ComPtr<ID3D12GraphicsCommandList> Played(CommandList list)
    {
        var native = ReferenceEquals(list, _now) ? _native.Now : _native.Frame;
        D3D12Player.Play(list.Words, native, _views);
        list.Reset();
        return native;
    }

    public void Dispose()
    {
        _native.Frame.Dispose();
        _native.Now.Dispose();
        _nowAllocator.Dispose();
        foreach (var allocator in _allocators)
        {
            allocator.Dispose();
        }
    }

    private static ComPtr<ID3D12GraphicsCommandList> MakeList(ComPtr<ID3D12Device> device, ComPtr<ID3D12CommandAllocator> allocator)
    {
        D3D12Errors.Check(device.CreateCommandList(0, CommandListType.Direct, allocator, default(ComPtr<ID3D12PipelineState>),
            out ComPtr<ID3D12GraphicsCommandList> list), "make a command list");
        D3D12Errors.Check(list.Close(), "close a command list");
        return list;
    }

    private static CommandList Begin(CommandList list, ComPtr<ID3D12GraphicsCommandList> native, ComPtr<ID3D12CommandAllocator> allocator)
    {
        D3D12Errors.Check(allocator.Reset(), "reset a command allocator");
        D3D12Errors.Check(native.Reset(allocator, default(ComPtr<ID3D12PipelineState>)), "reset a command list");
        list.Reset();
        return list;
    }
}
