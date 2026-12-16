using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// The descriptor heap of samplers shaders see. Bind groups that sample the same samplers share one run of them, as
/// the heap is small: each holder of a run takes it with <see cref="Take"/> and gives it back with <see cref="Free"/>.
/// </summary>
internal sealed unsafe class D3D12SamplerHeap : IDisposable
{
    private readonly ComPtr<ID3D12Device> _device;
    private readonly uint _step;
    private readonly D3D12Runs _runs = new(2048, "samplers");
    private readonly Dictionary<string, (int Start, int Users)> _shared = [];

    public D3D12SamplerHeap(ComPtr<ID3D12Device> device)
    {
        _device = device;
        Heap = D3D12Heaps.MakeHeap(device, DescriptorHeapType.Sampler, _runs.Size);
        _step = device.GetDescriptorHandleIncrementSize(DescriptorHeapType.Sampler);
    }

    public ComPtr<ID3D12DescriptorHeap> Heap { get; }

    /// <summary>
    /// The run holding <paramref name="samplers"/>, a default sampler where one is null, shared with every bind group
    /// that holds the same, known by <paramref name="key"/>; -1 when there are none.
    /// </summary>
    public int Take(SamplerDesc?[] samplers, string key)
    {
        if (samplers.Length == 0)
        {
            return -1;
        }

        if (_shared.TryGetValue(key, out var shared))
        {
            _shared[key] = (shared.Start, shared.Users + 1);
            return shared.Start;
        }

        int start = _runs.Take(samplers.Length);
        for (int i = 0; i < samplers.Length; i++)
        {
            var desc = samplers[i] ?? D3D12Slots.DefaultSampler;
            _device.CreateSampler(&desc, At(start + i));
        }

        _shared[key] = (start, 1);
        return start;
    }

    /// <summary>A run of <paramref name="count"/> default samplers of its own, which is never given back.</summary>
    public int TakeDefaults(int count)
    {
        int start = _runs.Take(count);
        var sampler = D3D12Slots.DefaultSampler;
        for (int i = 0; i < count; i++)
        {
            _device.CreateSampler(&sampler, At(start + i));
        }

        return start;
    }

    /// <summary>Writes <paramref name="sampler"/> into slot <paramref name="index"/>, of a run its holder owns alone.</summary>
    public void Write(int index, SamplerDesc sampler) => _device.CreateSampler(&sampler, At(index));

    public void Free(string key, int count)
    {
        if (count == 0)
        {
            return;
        }

        var (start, users) = _shared[key];
        if (users > 1)
        {
            _shared[key] = (start, users - 1);
            return;
        }

        _shared.Remove(key);
        _runs.Free(start, count);
    }

    public GpuDescriptorHandle GpuAt(int index) => new(Heap.GetGPUDescriptorHandleForHeapStart().Ptr + (ulong)(index * _step));

    public void Dispose() => Heap.Dispose();

    private CpuDescriptorHandle At(int index) => new(Heap.GetCPUDescriptorHandleForHeapStart().Ptr + (nuint)(index * _step));
}
