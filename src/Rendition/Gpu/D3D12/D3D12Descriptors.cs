using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// Descriptors of one kind that only the CPU sees, such as render target views, handed out one at a time from heaps of
/// <see cref="PageSize"/> and taken back when their view goes. A bind group copies what it needs into a heap the shaders
/// see when it's made.
/// </summary>
internal sealed unsafe class D3D12Descriptors(ComPtr<ID3D12Device> device, DescriptorHeapType type) : IDisposable
{
    private const int PageSize = 256;

    private readonly List<ComPtr<ID3D12DescriptorHeap>> _pages = [];
    private readonly Stack<nuint> _free = new();
    private readonly uint _step = device.GetDescriptorHandleIncrementSize(type);

    /// <summary>A descriptor to write a view into, which stays the caller's until <see cref="Free"/>.</summary>
    public CpuDescriptorHandle Take()
    {
        if (_free.Count == 0)
        {
            AddPage();
        }

        return new CpuDescriptorHandle(_free.Pop());
    }

    public void Free(CpuDescriptorHandle handle)
    {
        if (handle.Ptr != 0)
        {
            _free.Push(handle.Ptr);
        }
    }

    public void Dispose()
    {
        foreach (var page in _pages)
        {
            page.Dispose();
        }
    }

    private void AddPage()
    {
        var desc = new DescriptorHeapDesc { Type = type, NumDescriptors = PageSize };
        D3D12Errors.Check(device.CreateDescriptorHeap(&desc, out ComPtr<ID3D12DescriptorHeap> page), "make a descriptor heap");
        _pages.Add(page);
        nuint start = page.GetCPUDescriptorHandleForHeapStart().Ptr;
        for (int i = PageSize - 1; i >= 0; i--)
        {
            _free.Push(start + (nuint)(i * _step));
        }
    }
}
