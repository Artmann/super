using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// Buffer and texture writes waiting for the next submit, with their bytes in an upload ring: mapped pages of at least
/// <see cref="PageSize"/>, filled one after the other, each free again once the GPU is past the last submit that read it,
/// and given back to the device by <see cref="Trim"/> when no write has needed it for <see cref="SubmitsKept"/> submits.
/// A texture's rows go in 256 bytes apart, as Direct3D 12 copies them. Every submit records all of them first, in the
/// order they were asked for, in a list of their own that runs ahead of its work.
/// </summary>
internal sealed unsafe class D3D12Writes(ComPtr<ID3D12Device> device, D3D12Fence fence) : IDisposable
{
    public const long PageSize = 4 << 20;

    /// <summary>How many submits a page stays unused before it goes: 5 seconds at 60 frames a second.</summary>
    public const ulong SubmitsKept = 300;

    /// <summary>
    /// How many pages of <see cref="PageSize"/> stay however long they're unused: small steady writes fill one for
    /// hundreds of submits and need the other only until the GPU is done with the first.
    /// </summary>
    public const int PagesKept = 2;

    private const long RowAlignment = 256; // D3D12_TEXTURE_DATA_PITCH_ALIGNMENT
    private const long PlacementAlignment = 512; // D3D12_TEXTURE_DATA_PLACEMENT_ALIGNMENT

    // The Until of a page holding writes no list has recorded yet.
    private const ulong Unrecorded = ulong.MaxValue;

    private sealed class Page(ComPtr<ID3D12Resource> resource, byte* mapped, long size)
    {
        public ComPtr<ID3D12Resource> Resource { get; } = resource;
        public byte* Mapped { get; } = mapped;
        public long Size { get; } = size;
        public long Used { get; set; }

        // The fence value of the submit that reads what is in it, or Unrecorded until a list records it.
        public ulong Until { get; set; }
    }

    // A buffer write when Texture is null, else a texture's with the footprint its rows were laid out in.
    private readonly record struct Pending(int Id, D3D12Buffer? Buffer, D3D12Texture? Texture, Page Page, long From, long Offset,
        long Length, PlacedSubresourceFootprint Footprint, uint Subresource, (int Y, int Z) At);

    private readonly List<Page> _pages = [];
    private readonly List<Pending> _pending = [];

    /// <summary>How many writes wait for the next submit.</summary>
    public int Count => _pending.Count;

    /// <summary>How many bytes the pages hold, used or not.</summary>
    public long PageBytes => _pages.Sum(page => page.Size);

    /// <summary>Takes in <paramref name="bytes"/> to copy into buffer <paramref name="id"/> at <paramref name="offset"/>.</summary>
    public void Write(int id, D3D12Buffer buffer, long offset, ReadOnlySpan<byte> bytes)
    {
        var (page, from) = Take(bytes.Length, 4);
        bytes.CopyTo(new Span<byte>(page.Mapped + from, bytes.Length));
        _pending.Add(new Pending(id, buffer, null, page, from, offset, bytes.Length, default, 0, default));
    }

    /// <summary>Takes in <paramref name="bytes"/> to copy into the rows of <paramref name="texture"/> that <paramref name="write"/> picks.</summary>
    public void Write(int id, D3D12Texture texture, in TextureWrite write, ReadOnlySpan<byte> bytes)
    {
        var made = texture.Description;
        int rows = write.RowsIn(made, bytes.Length);
        // A block-compressed format's rows are counted in blocks, four texels apart.
        int block = GpuFormats.BlockRows(made.Format);
        int width = Math.Max(made.Width >> write.Mip, 1);
        int rowBytes = GpuFormats.Size(made.Format, width, block);
        int blockRows = (rows + block - 1) / block;
        long pitch = D3D12Buffers.Align(rowBytes, RowAlignment);
        var (page, from) = Take(pitch * blockRows, PlacementAlignment);
        for (int row = 0; row < blockRows; row++)
        {
            bytes.Slice(row * rowBytes, rowBytes).CopyTo(new Span<byte>(page.Mapped + from + row * pitch, rowBytes));
        }

        var footprint = new PlacedSubresourceFootprint
        {
            Offset = (ulong)from,
            Footprint = new SubresourceFootprint(texture.Format, (uint)D3D12Buffers.Align(width, block), (uint)D3D12Buffers.Align(rows, block), 1, (uint)pitch),
        };
        // A volume's layer is a depth slice of its one subresource.
        bool volume = made.Volume;
        _pending.Add(new Pending(id, null, texture, page, from, 0, 0, footprint, texture.Subresource(write.Mip, write.Layer),
            (write.FirstRow, volume ? write.Layer : 0)));
    }

    /// <summary>Drops what waits for buffer <paramref name="id"/>, which keeps what it held.</summary>
    public void Drop(int id) => _pending.RemoveAll(pending => pending.Texture is null && pending.Id == id);

    /// <summary>Drops what waits for <paramref name="texture"/>, which keeps what it held or is going.</summary>
    public void Drop(D3D12Texture texture) => _pending.RemoveAll(pending => ReferenceEquals(pending.Texture, texture));

    /// <summary>Records every waiting write into <paramref name="native"/>, in the order they were asked for.</summary>
    public void Record(ComPtr<ID3D12GraphicsCommandList> native, D3D12ListState state)
    {
        foreach (var pending in _pending)
        {
            if (pending.Texture is { } texture)
            {
                Copy(native, texture, pending);
                continue;
            }

            state.Use(native, pending.Id, pending.Buffer!, ResourceStates.CopyDest);
            native.CopyBufferRegion(pending.Buffer!.Resource, (ulong)pending.Offset, pending.Page.Resource, (ulong)pending.From,
                (ulong)pending.Length);
        }

        _pending.Clear();

        // The submit this list goes in signals the fence's next value, so the pages are free once the GPU is past it.
        foreach (var page in _pages)
        {
            if (page.Until == Unrecorded)
            {
                page.Until = fence.Next;
            }
        }
    }

    /// <summary>
    /// Frees a page no write has used for a while, so what a loading game wrote at once doesn't stay. It frees one a
    /// call, as freeing them all would hold up a frame, and keeps <see cref="PagesKept"/>. Called with each submit,
    /// whether it has writes or not.
    /// </summary>
    public void Trim()
    {
        int usual = 0;
        foreach (var page in _pages)
        {
            usual += page.Size == PageSize ? 1 : 0;
        }

        for (int i = _pages.Count - 1; i >= 0; i--)
        {
            var page = _pages[i];
            bool spare = page.Size > PageSize || usual > PagesKept;
            if (spare && page.Until != Unrecorded && page.Until + SubmitsKept < fence.Next && fence.Done(page.Until))
            {
                page.Resource.Dispose();
                _pages.RemoveAt(i);
                return;
            }
        }
    }

    public void Dispose()
    {
        foreach (var page in _pages)
        {
            page.Resource.Dispose();
        }

        _pages.Clear();
        _pending.Clear();
    }

    private static void Copy(ComPtr<ID3D12GraphicsCommandList> native, D3D12Texture texture, in Pending pending)
    {
        D3D12ListState.Move(native, texture.Resource, pending.Subresource, texture.Rest, ResourceStates.CopyDest);
        var destination = new TextureCopyLocation { PResource = texture.Resource, Type = TextureCopyType.SubresourceIndex };
        destination.Anonymous.SubresourceIndex = pending.Subresource;
        var source = new TextureCopyLocation { PResource = pending.Page.Resource, Type = TextureCopyType.PlacedFootprint };
        source.Anonymous.PlacedFootprint = pending.Footprint;
        native.CopyTextureRegion(&destination, 0, (uint)pending.At.Y, (uint)pending.At.Z, &source, (Box*)null);
        D3D12ListState.Move(native, texture.Resource, pending.Subresource, ResourceStates.CopyDest, texture.Rest);
    }

    // Room for length bytes at an offset that is a multiple of alignment, in a page no submit still reads, reserved for
    // the next submit.
    private (Page Page, long From) Take(long length, long alignment)
    {
        foreach (var page in _pages)
        {
            if (page.Until < fence.Next && fence.Done(page.Until))
            {
                page.Used = 0;
            }

            long from = D3D12Buffers.Align(page.Used, alignment);
            if (from + length <= page.Size)
            {
                return (Reserve(page, from, length), from);
            }
        }

        long size = Math.Max(PageSize, D3D12Buffers.Align(length, 64 << 10));
        var resource = D3D12Buffers.Make(device, HeapType.Upload, size, ResourceStates.GenericRead);
        byte* mapped = null;
        var none = new Silk.NET.Direct3D12.Range(0, 0);
        D3D12Errors.Check(resource.Map(0, &none, (void**)&mapped), "map an upload page");
        var made = new Page(resource, mapped, size);
        _pages.Add(made);
        return (Reserve(made, 0, length), 0);
    }

    // A page with writes not recorded yet waits for the submit that records them, whatever the fence does before it:
    // a WaitIdle signals the fence without a submit, which must not free it.
    private static Page Reserve(Page page, long from, long length)
    {
        page.Used = from + length;
        page.Until = Unrecorded;
        return page;
    }
}
