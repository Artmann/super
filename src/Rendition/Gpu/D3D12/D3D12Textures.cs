using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;
using Silk.NET.DXGI;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// A texture the layer made, in the GPU's own memory, and the state it rests in between commands: ready to be sampled,
/// or to be written by compute when only compute writes it. A command that needs it otherwise moves it there and back.
/// </summary>
internal sealed class D3D12Texture(ComPtr<ID3D12Resource> resource, in TextureDescription description, Format format, ResourceStates rest)
{
    public ComPtr<ID3D12Resource> Resource { get; } = resource;

    public TextureDescription Description { get; } = description;

    /// <summary>The resource's own format, which for depth is typeless, so it can be viewed as depth and as a float.</summary>
    public Format Format { get; } = format;

    public ResourceStates Rest { get; } = rest;

    /// <summary>The ids of the views made of it, which go with it.</summary>
    public List<int> Views { get; } = [];

    public bool Depth => Description.Format == GpuFormat.Depth32Float;

    /// <summary>How many subresources it has: a mip of each layer, or of the one volume.</summary>
    public int Subresources => Description.Mips * (Description.Volume ? 1 : Description.Layers);

    /// <summary>Whether a list being played holds some of it away from <see cref="Rest"/>, as <see cref="States"/> says.</summary>
    public bool Held { get; set; }

    /// <summary>Each subresource's state while <see cref="Held"/>, made the first time it's held and kept for the next.</summary>
    public ResourceStates[]? States { get; set; }

    /// <summary>The subresource of <paramref name="mip"/> of <paramref name="layer"/>; a volume's layers are slices of its one.</summary>
    public uint Subresource(int mip, int layer) => (uint)(Description.Volume ? mip : mip + layer * Description.Mips);
}

/// <summary>The textures the layer made, each a committed resource made in the state it rests in.</summary>
internal sealed unsafe class D3D12Textures(ComPtr<ID3D12Device> device) : IDisposable
{
    public IdTable<D3D12Texture> Table { get; } = new();

    /// <inheritdoc cref="GpuDevice.CreateTexture"/>
    public TextureId Create(in TextureDescription description)
    {
        bool depth = description.Format == GpuFormat.Depth32Float;
        var flags = ResourceFlags.None;
        if (description.Usage.HasFlag(TextureUsage.RenderTarget))
        {
            flags |= depth ? ResourceFlags.AllowDepthStencil : ResourceFlags.AllowRenderTarget;
        }

        if (description.Usage.HasFlag(TextureUsage.Storage))
        {
            flags |= ResourceFlags.AllowUnorderedAccess;
        }

        // Depth is made typeless, so it can be drawn to as 32-bit depth and sampled as a 32-bit float.
        var format = depth ? Format.FormatR32Typeless : D3D12Formats.ToDxgi(description.Format);
        var desc = new ResourceDesc
        {
            Dimension = description.Volume ? ResourceDimension.Texture3D : ResourceDimension.Texture2D,
            Width = (ulong)description.Width,
            Height = (uint)description.Height,
            DepthOrArraySize = (ushort)description.Layers,
            MipLevels = (ushort)description.Mips,
            Format = format,
            SampleDesc = new SampleDesc(1, 0),
            Flags = flags,
        };
        var rest = RestOf(description, depth);
        var heap = new HeapProperties { Type = HeapType.Default };
        D3D12Errors.Check(device.CreateCommittedResource(&heap, HeapFlags.None, &desc, rest, null,
            out ComPtr<ID3D12Resource> resource), "make a texture");
        return new TextureId(Table.Add(new D3D12Texture(resource, description, format, rest)));
    }

    /// <summary>Forgets the texture and hands it back; its views and writes are the caller's to drop first.</summary>
    public D3D12Texture Remove(TextureId id)
    {
        var texture = Table[id.Value];
        Table.Remove(id.Value);
        return texture;
    }

    public void Dispose()
    {
        foreach (var texture in Table.Items)
        {
            texture.Resource.Dispose();
        }
    }

    // Where a texture waits between commands: depth ready to be tested and sampled, a texture only compute writes ready
    // for that, and everything else ready to be sampled by any stage.
    private static ResourceStates RestOf(in TextureDescription description, bool depth)
    {
        const ResourceStates sampled = ResourceStates.PixelShaderResource | ResourceStates.NonPixelShaderResource;
        if (depth)
        {
            return ResourceStates.DepthRead | sampled;
        }

        // As Vulkan's backend decides between General and ready to sample: a texture also drawn to rests ready to sample.
        bool computeOnly = description.Usage.HasFlag(TextureUsage.Storage)
            && (description.Usage & (TextureUsage.RenderTarget | TextureUsage.Sampled)) == 0;
        return computeOnly ? ResourceStates.UnorderedAccess : sampled;
    }
}
