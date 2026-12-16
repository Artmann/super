using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// Captures of the window's frames: each frame's image is copied into a buffer the CPU reads once that frame is done.
/// </summary>
internal sealed unsafe class D3D12Captures(ComPtr<ID3D12Device> device) : IDisposable
{
    private const int RowAlignment = 256; // D3D12_TEXTURE_DATA_PITCH_ALIGNMENT

    private readonly List<Copied> _copied = [];

    /// <summary>Records copying <paramref name="image"/>, which is in CopySource, for <paramref name="capture"/>.</summary>
    public void Copy(ComPtr<ID3D12GraphicsCommandList> native, ComPtr<ID3D12Resource> image, (int Width, int Height) size,
        FrameCapture capture)
    {
        int rowPitch = (size.Width * 4 + RowAlignment - 1) / RowAlignment * RowAlignment;
        var heap = new HeapProperties { Type = HeapType.Readback };
        var desc = new ResourceDesc
        {
            Dimension = ResourceDimension.Buffer,
            Width = (ulong)(rowPitch * size.Height),
            Height = 1,
            DepthOrArraySize = 1,
            MipLevels = 1,
            SampleDesc = new Silk.NET.DXGI.SampleDesc(1, 0),
            Layout = TextureLayout.LayoutRowMajor,
        };
        D3D12Errors.Check(device.CreateCommittedResource(&heap, HeapFlags.None, &desc, ResourceStates.CopyDest, null,
            out ComPtr<ID3D12Resource> buffer), "make a capture's buffer");

        var destination = new TextureCopyLocation { PResource = buffer, Type = TextureCopyType.PlacedFootprint };
        destination.Anonymous.PlacedFootprint = new PlacedSubresourceFootprint
        {
            Footprint = new SubresourceFootprint(D3D12Swapchain.ImageFormat, (uint)size.Width, (uint)size.Height, 1, (uint)rowPitch),
        };
        var source = new TextureCopyLocation { PResource = image, Type = TextureCopyType.SubresourceIndex };
        source.Anonymous.SubresourceIndex = 0;
        native.CopyTextureRegion(&destination, 0, 0, 0, &source, (Box*)null);
        _copied.Add(new Copied(capture, buffer, size.Width, size.Height, rowPitch));
    }

    /// <summary>Completes the captures of <paramref name="frame"/>, which must be done.</summary>
    public void Collect(int frame, GpuFormat format)
    {
        for (int i = _copied.Count - 1; i >= 0; i--)
        {
            var copied = _copied[i];
            if (copied.Capture.Frame != frame)
            {
                continue;
            }

            copied.Capture.Complete(copied.Read(format), copied.Width, copied.Height);
            copied.Buffer.Dispose();
            _copied.RemoveAt(i);
        }
    }

    public void Dispose()
    {
        foreach (var copied in _copied)
        {
            copied.Buffer.Dispose();
        }

        _copied.Clear();
    }

    /// <summary>A capture copied into <see cref="Buffer"/>, whose rows are <see cref="RowPitch"/> bytes apart.</summary>
    private readonly record struct Copied(FrameCapture Capture, ComPtr<ID3D12Resource> Buffer, int Width, int Height, int RowPitch)
    {
        public byte[] Read(GpuFormat format)
        {
            void* mapped = null;
            D3D12Errors.Check(Buffer.Map(0, (Silk.NET.Direct3D12.Range*)null, &mapped), "read a capture");
            try
            {
                var packed = new byte[Width * Height * 4];
                for (int row = 0; row < Height; row++)
                {
                    new ReadOnlySpan<byte>((byte*)mapped + row * RowPitch, Width * 4).CopyTo(packed.AsSpan(row * Width * 4));
                }

                return GpuFormats.ToRgba(packed, format);
            }
            finally
            {
                Buffer.Unmap(0, (Silk.NET.Direct3D12.Range*)null);
            }
        }
    }
}
