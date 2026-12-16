using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// What the Direct3D 12 backend makes: buffers, textures and their views, samplers and query sets, the writes waiting
/// for the next submit, and the copies that play between passes. See "Direct3D 12" in docs/design/gpu-layer.md.
/// </summary>
internal sealed class D3D12Resources : IDisposable
{
    public D3D12Resources(ComPtr<ID3D12Device> device, D3D12Fence fence, IdTable<D3D12View> views, bool copied)
    {
        Buffers = new D3D12Buffers(device, fence, copied);
        Textures = new D3D12Textures(device);
        Views = new D3D12Views(device, views);
        ViewTable = views;
        Writes = new D3D12Writes(device, fence);
        Queries = new D3D12QuerySets(device, fence);
        Copies = new D3D12Copies(device, Buffers, Textures.Table);
    }

    public D3D12Buffers Buffers { get; }

    public D3D12Textures Textures { get; }

    public D3D12Views Views { get; }

    /// <summary>Every view by id, the window's images among them, as render passes name them.</summary>
    public IdTable<D3D12View> ViewTable { get; }

    public D3D12Writes Writes { get; }

    public D3D12QuerySets Queries { get; }

    public D3D12Samplers Samplers { get; } = new();

    public D3D12Copies Copies { get; }

    /// <inheritdoc cref="GpuDevice.WriteBuffer"/>
    public void Write(BufferId id, long offset, ReadOnlySpan<byte> bytes)
    {
        var buffer = Buffers.Table[id.Value];
        BufferRules.CheckWrite(buffer.Description.Usage, buffer.Description.Size, offset, bytes.Length);
        Buffers.Reads.CheckCopy(id.Value);
        if (bytes.Length > 0)
        {
            Writes.Write(id.Value, buffer, offset, bytes);
        }
    }

    /// <summary>Releases the buffer at once, dropping what waits to be written into it: the frames that used it must be done.</summary>
    public void Destroy(BufferId id)
    {
        Writes.Drop(id.Value);
        Buffers.Destroy(id);
    }

    /// <summary>Releases the texture and its views at once, dropping its waiting writes: the frames that used them must be done.</summary>
    public void Destroy(TextureId id)
    {
        var texture = Textures.Remove(id);
        Writes.Drop(texture);
        Views.Remove(texture);
        texture.Resource.Dispose();
    }

    public void Dispose()
    {
        foreach (var texture in Textures.Table.Items.ToList())
        {
            Views.Remove(texture);
        }

        Copies.Dispose();
        Queries.Dispose();
        Writes.Dispose();
        Views.Dispose();
        Textures.Dispose();
        Buffers.Dispose();
    }
}
