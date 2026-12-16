using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;
using Silk.NET.DXGI;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// Writes views into slots of the heap of buffer and image views shaders see: the views a bind group's binds make, and
/// views of nothing for the slots a group leaves out, which read zeros.
/// </summary>
internal sealed unsafe class D3D12Slots : IDisposable
{
    private readonly ComPtr<ID3D12Device> _device;
    private readonly D3D12Heaps _heaps;

    // A small buffer null constant buffer views stand for, since a constant buffer view of nothing isn't allowed.
    private readonly ComPtr<ID3D12Resource> _empty;

    public D3D12Slots(ComPtr<ID3D12Device> device, D3D12Heaps heaps)
    {
        _device = device;
        _heaps = heaps;
        _empty = D3D12Buffers.Make(device, HeapType.Default, 256, ResourceStates.Common);
    }

    /// <summary>What a sampler slot nothing was bound to samples with: the nearest texel, clamped.</summary>
    public static SamplerDesc DefaultSampler => new()
    {
        Filter = Filter.MinMagMipPoint,
        AddressU = TextureAddressMode.Clamp,
        AddressV = TextureAddressMode.Clamp,
        AddressW = TextureAddressMode.Clamp,
        MaxAnisotropy = 1,
        ComparisonFunc = ComparisonFunc.Never,
    };

    /// <summary>Copies the view a texture's view made into slot <paramref name="index"/>.</summary>
    public void Copy(int index, CpuDescriptorHandle view) =>
        _device.CopyDescriptorsSimple(1, _heaps.ResourceAt(index), view, DescriptorHeapType.CbvSrvUav);

    /// <summary>A constant buffer view of <paramref name="size"/> bytes of <paramref name="buffer"/> at slot <paramref name="index"/>.</summary>
    public void WriteConstants(int index, ComPtr<ID3D12Resource> buffer, long size)
    {
        var desc = new ConstantBufferViewDesc
        {
            BufferLocation = buffer.GetGPUVirtualAddress(),
            SizeInBytes = (uint)D3D12Buffers.Align(size, 256),
        };
        _device.CreateConstantBufferView(&desc, _heaps.ResourceAt(index));
    }

    /// <summary>
    /// A view of all of <paramref name="buffer"/>, or of nothing when it's null, as the bytes spirv-cross reads a storage
    /// buffer through, at slot <paramref name="index"/>; one compute writes when <paramref name="written"/>.
    /// </summary>
    public void WriteRaw(int index, ComPtr<ID3D12Resource> buffer, long size, bool written)
    {
        uint words = (uint)Math.Max(size / 4, 1);
        if (written)
        {
            var uav = new UnorderedAccessViewDesc { Format = Format.FormatR32Typeless, ViewDimension = UavDimension.Buffer };
            uav.Anonymous.Buffer = new BufferUav { NumElements = words, Flags = BufferUavFlags.Raw };
            _device.CreateUnorderedAccessView(buffer, default(ComPtr<ID3D12Resource>), &uav, _heaps.ResourceAt(index));
            return;
        }

        var srv = new ShaderResourceViewDesc
        {
            Format = Format.FormatR32Typeless,
            ViewDimension = SrvDimension.Buffer,
            Shader4ComponentMapping = D3D12Views.SameChannels,
        };
        srv.Anonymous.Buffer = new BufferSrv { NumElements = words, Flags = BufferSrvFlags.Raw };
        _device.CreateShaderResourceView(buffer, &srv, _heaps.ResourceAt(index));
    }

    /// <summary>A view of nothing at slot <paramref name="index"/>, of the kind a binding of <paramref name="kind"/> holds; one compute writes when <paramref name="written"/>.</summary>
    public void WriteNull(int index, ResourceKind kind, bool written)
    {
        switch (kind)
        {
            case ResourceKind.UniformBuffer:
                WriteConstants(index, _empty, 256);
                break;
            case ResourceKind.StorageBuffer:
                WriteRaw(index, default, 4, written);
                break;
            case ResourceKind.StorageImage when written:
                var uav = new UnorderedAccessViewDesc { Format = Format.FormatR8G8B8A8Unorm, ViewDimension = UavDimension.Texture2D };
                _device.CreateUnorderedAccessView(default(ComPtr<ID3D12Resource>), default(ComPtr<ID3D12Resource>), &uav, _heaps.ResourceAt(index));
                break;
            default:
                WriteNullTexture(_device, _heaps.ResourceAt(index), SrvDimension.Texture2D);
                break;
        }
    }

    /// <summary>A view of no texture of <paramref name="dimension"/>, a 2D texture or 2D array, at <paramref name="handle"/>.</summary>
    public static void WriteNullTexture(ComPtr<ID3D12Device> device, CpuDescriptorHandle handle, SrvDimension dimension)
    {
        var desc = new ShaderResourceViewDesc
        {
            Format = Format.FormatR8G8B8A8Unorm,
            ViewDimension = dimension,
            Shader4ComponentMapping = D3D12Views.SameChannels,
        };
        if (dimension == SrvDimension.Texture2Darray)
        {
            desc.Anonymous.Texture2DArray = new Tex2DArraySrv(0, 1, 0, 1, 0, 0);
        }
        else
        {
            desc.Anonymous.Texture2D = new Tex2DSrv(0, 1, 0, 0);
        }

        device.CreateShaderResourceView(default(ComPtr<ID3D12Resource>), &desc, handle);
    }

    public void Dispose() => _empty.Dispose();
}
