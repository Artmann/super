using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// The two descriptor heaps shaders see, one of buffer and image views and one of samplers, which every command list
/// binds once as it opens. A bind group is a run in each, written when it's made, so setting it is two table handles.
/// Bind groups that sample the same samplers share one run of them, as the sampler heap is small. The renderer's texture
/// table and the material's texture arrays, arrays without a size, read runs of their own, a texture and a sampler for
/// each slot, which hold views of nothing until <see cref="D3D12MaterialTable"/> writes them. See "Direct3D 12" in
/// docs/design/gpu-layer.md.
/// </summary>
internal sealed unsafe class D3D12Heaps : IDisposable
{
    /// <summary>How many textures the texture table's run holds, of the array without a size at space 16.</summary>
    public const int TableSize = 1024;

    /// <summary>How many texture arrays the material's run holds, of the array without a size at space 17.</summary>
    public const int ArraysSize = 256;

    private readonly ComPtr<ID3D12Device> _device;
    private readonly ComPtr<ID3D12DescriptorHeap> _resources;
    private readonly uint _step;
    private readonly D3D12Runs _runs = new(65536, "buffer and image views");

    public D3D12Heaps(ComPtr<ID3D12Device> device)
    {
        _device = device;
        _resources = MakeHeap(device, DescriptorHeapType.CbvSrvUav, _runs.Size);
        _step = device.GetDescriptorHandleIncrementSize(DescriptorHeapType.CbvSrvUav);
        Slots = new D3D12Slots(device, this);
        Samplers = new D3D12SamplerHeap(device);

        Table = MakeShared(TableSize, SrvDimension.Texture2D);
        Arrays = MakeShared(ArraysSize, SrvDimension.Texture2Darray);
    }

    /// <summary>Writes views into the slots of the heap of buffer and image views.</summary>
    public D3D12Slots Slots { get; }

    public D3D12SamplerHeap Samplers { get; }

    /// <summary>The texture table's runs, for the arrays without a size at space 16.</summary>
    public D3D12TableRun Table { get; }

    /// <summary>The material's texture arrays' runs, for the arrays without a size at space 17.</summary>
    public D3D12TableRun Arrays { get; }

    /// <summary>A descriptor heap shaders see, of <paramref name="count"/> descriptors of <paramref name="type"/>.</summary>
    public static ComPtr<ID3D12DescriptorHeap> MakeHeap(ComPtr<ID3D12Device> device, DescriptorHeapType type, int count)
    {
        var desc = new DescriptorHeapDesc { Type = type, NumDescriptors = (uint)count, Flags = DescriptorHeapFlags.ShaderVisible };
        D3D12Errors.Check(device.CreateDescriptorHeap(&desc, out ComPtr<ID3D12DescriptorHeap> heap), "make a descriptor heap shaders see");
        return heap;
    }

    /// <summary>Binds both heaps to <paramref name="native"/>, as every list must before it sets a table.</summary>
    public void Bind(ComPtr<ID3D12GraphicsCommandList> native)
    {
        var heaps = stackalloc ID3D12DescriptorHeap*[] { _resources.Handle, Samplers.Heap.Handle };
        native.SetDescriptorHeaps(2, heaps);
    }

    /// <summary>A run of <paramref name="count"/> buffer and image views, which stays the caller's until <see cref="FreeResources"/>.</summary>
    public int TakeResources(int count) => count == 0 ? -1 : _runs.Take(count);

    public void FreeResources(int start, int count)
    {
        if (count > 0)
        {
            _runs.Free(start, count);
        }
    }

    public CpuDescriptorHandle ResourceAt(int index) => new(_resources.GetCPUDescriptorHandleForHeapStart().Ptr + (nuint)(index * _step));

    public GpuDescriptorHandle GpuResourceAt(int index) => new(_resources.GetGPUDescriptorHandleForHeapStart().Ptr + (ulong)(index * _step));

    public void Dispose()
    {
        Slots.Dispose();
        Samplers.Dispose();
        _resources.Dispose();
    }

    // A run of count views of nothing and count default samplers, for an array without a size to read.
    private D3D12TableRun MakeShared(int count, SrvDimension dimension)
    {
        int resources = _runs.Take(count);
        for (int i = 0; i < count; i++)
        {
            D3D12Slots.WriteNullTexture(_device, ResourceAt(resources + i), dimension);
        }

        int samplers = Samplers.TakeDefaults(count);
        return new D3D12TableRun(resources, samplers, GpuResourceAt(resources), Samplers.GpuAt(samplers));
    }
}

/// <summary>
/// A run of views and the run of samplers beside it that a table without a size reads: where each starts in its heap,
/// and the same as handles shaders see.
/// </summary>
internal readonly record struct D3D12TableRun(int Resource, int Sampler, GpuDescriptorHandle Resources, GpuDescriptorHandle Samplers);

/// <summary>Hands out runs of slots from a heap of <see cref="Size"/>, first fit, joining a run given back to the free ones beside it.</summary>
internal sealed class D3D12Runs(int size, string holds)
{
    // Free runs by start, kept in order, with none touching.
    private readonly List<(int Start, int Count)> _free = [(0, size)];

    /// <summary>How many slots the heap holds.</summary>
    public int Size => size;

    public int Take(int count)
    {
        for (int i = 0; i < _free.Count; i++)
        {
            var (start, free) = _free[i];
            if (free < count)
            {
                continue;
            }

            if (free == count)
            {
                _free.RemoveAt(i);
            }
            else
            {
                _free[i] = (start + count, free - count);
            }

            return start;
        }

        throw new InvalidOperationException(
            $"The descriptor heap of {holds} has no run of {count} left of its {size}; destroy bind groups that are no longer used.");
    }

    public void Free(int start, int count)
    {
        int at = 0;
        while (at < _free.Count && _free[at].Start < start)
        {
            at++;
        }

        _free.Insert(at, (start, count));
        if (at + 1 < _free.Count && _free[at].Start + _free[at].Count == _free[at + 1].Start)
        {
            _free[at] = (_free[at].Start, _free[at].Count + _free[at + 1].Count);
            _free.RemoveAt(at + 1);
        }

        if (at > 0 && _free[at - 1].Start + _free[at - 1].Count == _free[at].Start)
        {
            _free[at - 1] = (_free[at - 1].Start, _free[at - 1].Count + _free[at].Count);
            _free.RemoveAt(at);
        }
    }
}
