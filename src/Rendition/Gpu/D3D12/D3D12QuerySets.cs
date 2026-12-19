using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// The layer's query sets on Direct3D 12: a heap of timestamp queries each, and a readback buffer each query is resolved
/// into as soon as it is written. A set reads once every query was written and the last submit that wrote one is done.
/// </summary>
internal sealed unsafe class D3D12QuerySets(ComPtr<ID3D12Device> device, D3D12Fence fence) : IDisposable
{
    private sealed class QuerySet(ComPtr<ID3D12QueryHeap> heap, ComPtr<ID3D12Resource> results, ulong* mapped, int count)
    {
        public ComPtr<ID3D12QueryHeap> Heap { get; } = heap;
        public ComPtr<ID3D12Resource> Results { get; } = results;
        public ulong* Mapped { get; } = mapped;

        // The fence value of the submit that last wrote each query, or 0 for one never written.
        public ulong[] WrittenAt { get; } = new ulong[count];

        public void Dispose()
        {
            Results.Dispose();
            Heap.Dispose();
        }
    }

    private readonly IdTable<QuerySet> _sets = new();

    /// <summary>How many ticks the queue's clock counts a second, which the queue sets once it is made.</summary>
    public ulong Frequency { get; set; }

    /// <inheritdoc cref="GpuDevice.CreateQuerySet"/>
    public QuerySetId Create(int count)
    {
        var desc = new QueryHeapDesc { Type = QueryHeapType.Timestamp, Count = (uint)count };
        D3D12Errors.Check(device.CreateQueryHeap(&desc, out ComPtr<ID3D12QueryHeap> heap), "make a query heap");
        var results = D3D12Buffers.Make(device, HeapType.Readback, count * sizeof(ulong), ResourceStates.CopyDest);
        ulong* mapped = null;
        var all = new Silk.NET.Direct3D12.Range(0, (nuint)(count * sizeof(ulong)));
        D3D12Errors.Check(results.Map(0, &all, (void**)&mapped), "map a query set's results");
        return new QuerySetId(_sets.Add(new QuerySet(heap, results, mapped, count)));
    }

    /// <summary>Plays a <see cref="Command.WriteTimestamp"/>: the time once the work before has run, resolved straight into the set's results.</summary>
    public void Write(ComPtr<ID3D12GraphicsCommandList> native, int id, int index)
    {
        var set = _sets[id];
        native.EndQuery(set.Heap, QueryType.Timestamp, (uint)index);
        native.ResolveQueryData(set.Heap, QueryType.Timestamp, (uint)index, 1, set.Results, (ulong)(index * sizeof(ulong)));
    }

    /// <summary>Tags the queries a list wrote with the fence value of the submit that ran it.</summary>
    public void Submitted(List<(int Set, int Index)> stamps, ulong value)
    {
        foreach (var (id, index) in stamps)
        {
            _sets[id].WrittenAt[index] = value;
        }

        stamps.Clear();
    }

    /// <inheritdoc cref="GpuDevice.Read(QuerySetId, Span{ulong})"/>
    public bool Read(QuerySetId id, Span<ulong> nanoseconds)
    {
        var set = _sets[id.Value];
        var written = set.WrittenAt.AsSpan(0, nanoseconds.Length);
        if (written.Contains(0ul) || !fence.Done(Max(written)))
        {
            return false;
        }

        // In decimal, since ticks since the GPU started don't fit a double's 53 bits exactly.
        decimal period = 1_000_000_000m / Frequency;
        for (int i = 0; i < nanoseconds.Length; i++)
        {
            nanoseconds[i] = (ulong)(set.Mapped[i] * period);
        }

        return true;
    }

    public void Destroy(QuerySetId id)
    {
        var set = _sets[id.Value];
        _sets.Remove(id.Value);
        set.Dispose();
    }

    public void Dispose()
    {
        foreach (var set in _sets.Items)
        {
            set.Dispose();
        }
    }

    private static ulong Max(ReadOnlySpan<ulong> values)
    {
        ulong max = 0;
        foreach (ulong value in values)
        {
            max = Math.Max(max, value);
        }

        return max;
    }
}
