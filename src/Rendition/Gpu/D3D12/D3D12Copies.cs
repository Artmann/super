using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// Plays the copies and clears a <see cref="CommandList"/> makes between passes. A copy into a buffer whose read is out
/// throws, as WebGPU can't copy into a buffer it is mapping. A texture moves from where it rests to be copied and back,
/// one subresource at a time. Rows copied into a buffer sit the 256 bytes apart WebGPU asks for, which is what
/// Direct3D 12 asks too.
/// </summary>
internal sealed unsafe class D3D12Copies : IDisposable
{
    /// <summary>How much of a buffer one copy from <see cref="_zeros"/> clears.</summary>
    private const int ZeroSize = 64 << 10;

    private const int PlacementAlignment = 512; // D3D12_TEXTURE_DATA_PLACEMENT_ALIGNMENT

    private readonly D3D12Buffers _buffers;
    private readonly IdTable<D3D12Texture> _textures;

    // An upload buffer of zeros, which clears copy from, since Direct3D 12 has no clear for buffers that aren't storage.
    private readonly ComPtr<ID3D12Resource> _zeros;

    public D3D12Copies(ComPtr<ID3D12Device> device, D3D12Buffers buffers, IdTable<D3D12Texture> textures)
    {
        (_buffers, _textures) = (buffers, textures);
        _zeros = D3D12Buffers.Make(device, HeapType.Upload, ZeroSize, ResourceStates.GenericRead);
        byte* mapped = null;
        var none = new Silk.NET.Direct3D12.Range(0, 0);
        D3D12Errors.Check(_zeros.Map(0, &none, (void**)&mapped), "map the buffer of zeros");
        new Span<byte>(mapped, ZeroSize).Clear();
        _zeros.Unmap(0, (Silk.NET.Direct3D12.Range*)null);
    }

    /// <summary>Plays a <see cref="Command.CopyBuffer"/> whose words follow it.</summary>
    public void Buffer(ComPtr<ID3D12GraphicsCommandList> native, ReadOnlySpan<int> words, D3D12ListState state)
    {
        _buffers.Reads.CheckCopy(words[3]);
        var (source, destination) = (_buffers.Table[words[1]], _buffers.Table[words[3]]);
        state.Use(native, words[1], source, ResourceStates.CopySource);
        state.Use(native, words[3], destination, ResourceStates.CopyDest);
        native.CopyBufferRegion(destination.Resource, (ulong)words[4], source.Resource, (ulong)words[2], (ulong)words[5]);
    }

    /// <summary>Plays a <see cref="Command.ClearBuffer"/> whose words follow it, as copies from the buffer of zeros.</summary>
    public void Clear(ComPtr<ID3D12GraphicsCommandList> native, ReadOnlySpan<int> words, D3D12ListState state)
    {
        _buffers.Reads.CheckCopy(words[1]);
        var buffer = _buffers.Table[words[1]];
        for (int done = 0; done < words[3]; done += ZeroSize)
        {
            state.Use(native, words[1], buffer, ResourceStates.CopyDest);
            native.CopyBufferRegion(buffer.Resource, (ulong)(words[2] + done), _zeros, 0, (ulong)Math.Min(ZeroSize, words[3] - done));
        }
    }

    /// <summary>
    /// Plays a <see cref="Command.CopyTextureToBuffer"/> whose words follow it: each layer's rows, a layer's height of
    /// rows after the last, or a volume's slices as one box.
    /// </summary>
    public void ToBuffer(ComPtr<ID3D12GraphicsCommandList> native, ReadOnlySpan<int> words, D3D12ListState state)
    {
        var texture = _textures[words[1]];
        var (mip, x, y, width, height, firstLayer, layers) = (words[2], words[3], words[4], words[5], words[6], words[7], words[8]);
        var (offset, bytesPerRow) = (words[10], words[11]);
        _buffers.Reads.CheckCopy(words[9]);
        var buffer = _buffers.Table[words[9]];
        var format = texture.Description.Format;
        int block = GpuFormats.BlockRows(format);
        int rowBytes = BufferRules.CheckRow(format, width, bytesPerRow);
        // One row may be given fewer bytes than Direct3D 12's 256-byte pitch, which only spaces rows that follow it.
        uint pitch = (uint)(height <= block && layers == 1 ? D3D12Buffers.Align(rowBytes, 256) : bytesPerRow);
        state.Use(native, words[9], buffer, ResourceStates.CopyDest);
        state.Lent.GiveBack(native, texture);
        bool volume = texture.Description.Volume;
        int copies = volume ? 1 : layers;
        for (int layer = 0; layer < copies; layer++)
        {
            long at = offset + (long)layer * ((height + block - 1) / block) * bytesPerRow;
            if (at % PlacementAlignment != 0)
            {
                throw new NotSupportedException(
                    $"Direct3D 12 copies a texture into a buffer at offsets that are multiples of {PlacementAlignment}; {at} isn't.");
            }

            var footprint = new PlacedSubresourceFootprint
            {
                Offset = (ulong)at,
                Footprint = new SubresourceFootprint(texture.Format, (uint)D3D12Buffers.Align(width, block),
                    (uint)D3D12Buffers.Align(height, block), volume ? (uint)layers : 1, pitch),
            };
            var box = new Box((uint)x, (uint)y, volume ? (uint)firstLayer : 0, (uint)(x + width), (uint)(y + height),
                volume ? (uint)(firstLayer + layers) : 1);
            uint subresource = texture.Subresource(mip, volume ? 0 : firstLayer + layer);
            Copy(native, (texture, subresource), (buffer.Resource, footprint), box);
        }
    }

    /// <summary>Plays a <see cref="Command.CopyTextureToTexture"/> whose words follow it, layer by layer. Only between 2D textures and their layers.</summary>
    public void Between(ComPtr<ID3D12GraphicsCommandList> native, ReadOnlySpan<int> words, D3D12ListState state)
    {
        var (source, destination) = (_textures[words[1]], _textures[words[9]]);
        if (source.Description.Volume || destination.Description.Volume)
        {
            throw new NotSupportedException("The Direct3D 12 backend copies between 2D textures only, not volumes.");
        }

        state.Lent.GiveBack(native, source);
        state.Lent.GiveBack(native, destination);
        var (x, y, width, height) = ((uint)words[3], (uint)words[4], (uint)words[5], (uint)words[6]);
        for (int layer = 0; layer < words[8]; layer++)
        {
            uint read = source.Subresource(words[2], words[7] + layer);
            uint written = destination.Subresource(words[10], words[13] + layer);
            D3D12ListState.Move(native, source.Resource, read, source.Rest, ResourceStates.CopySource);
            D3D12ListState.Move(native, destination.Resource, written, destination.Rest, ResourceStates.CopyDest);
            var to = new TextureCopyLocation { PResource = destination.Resource, Type = TextureCopyType.SubresourceIndex };
            to.Anonymous.SubresourceIndex = written;
            var from = new TextureCopyLocation { PResource = source.Resource, Type = TextureCopyType.SubresourceIndex };
            from.Anonymous.SubresourceIndex = read;
            var box = new Box(x, y, 0, x + width, y + height, 1);
            native.CopyTextureRegion(&to, (uint)words[11], (uint)words[12], 0, &from, &box);
            D3D12ListState.Move(native, destination.Resource, written, ResourceStates.CopyDest, destination.Rest);
            D3D12ListState.Move(native, source.Resource, read, ResourceStates.CopySource, source.Rest);
        }
    }

    public void Dispose() => _zeros.Dispose();

    // Copies the box of one subresource of a texture into a buffer laid out as the footprint says, moving the texture
    // from where it rests to be copied from and back.
    private static void Copy(ComPtr<ID3D12GraphicsCommandList> native, (D3D12Texture Texture, uint Subresource) source,
        (ComPtr<ID3D12Resource> Buffer, PlacedSubresourceFootprint Footprint) destination, Box box)
    {
        var (texture, subresource) = source;
        D3D12ListState.Move(native, texture.Resource, subresource, texture.Rest, ResourceStates.CopySource);
        var to = new TextureCopyLocation { PResource = destination.Buffer, Type = TextureCopyType.PlacedFootprint };
        to.Anonymous.PlacedFootprint = destination.Footprint;
        var from = new TextureCopyLocation { PResource = texture.Resource, Type = TextureCopyType.SubresourceIndex };
        from.Anonymous.SubresourceIndex = subresource;
        native.CopyTextureRegion(&to, 0, 0, 0, &from, &box);
        D3D12ListState.Move(native, texture.Resource, subresource, ResourceStates.CopySource, texture.Rest);
    }
}
