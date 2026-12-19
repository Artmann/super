using Silk.NET.Core.Native;
using Silk.NET.Direct3D12;
using Silk.NET.DXGI;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// A view the backend names by id: the image it is of and its render target or depth descriptor, for a window's image
/// or a texture drawn to, and for a texture also the descriptors shaders read it and compute writes it through, which a
/// bind group copies. A descriptor the view has none of is zero.
/// </summary>
internal readonly record struct D3D12View(ComPtr<ID3D12Resource> Resource, CpuDescriptorHandle Target)
{
    /// <summary>The texture it is of, or 0 for a window's image, which the swapchain moves itself.</summary>
    public int Texture { get; init; }

    /// <summary>The shader resource view shaders sample it through.</summary>
    public CpuDescriptorHandle Shader { get; init; }

    /// <summary>
    /// For a plain 2D view, the same texels as a 2D array of one layer, for a shader that reads the binding as an array;
    /// zero for any other view, whose <see cref="Shader"/> serves both.
    /// </summary>
    public CpuDescriptorHandle ArrayShader { get; init; }

    /// <summary>The unordered access view compute writes its first mip through.</summary>
    public CpuDescriptorHandle Storage { get; init; }

    /// <summary>Whether <see cref="D3D12View.Target"/> is a depth view rather than a render target view.</summary>
    public bool Depth { get; init; }

    public int Mip { get; init; }

    /// <summary>How many mips from <see cref="Mip"/> shaders sample through it.</summary>
    public int Mips { get; init; } = 1;

    public int Layer { get; init; }

    public int Layers { get; init; } = 1;

    /// <summary>A depth view's descriptor for a pass that only tests against it, so shaders may sample it meanwhile.</summary>
    public CpuDescriptorHandle ReadOnlyTarget { get; init; }

    /// <summary>The size of its mip, which a render pass's viewport and scissor cover until told otherwise.</summary>
    public int Width { get; init; }

    public int Height { get; init; }
}

/// <summary>
/// The views of the layer's textures, with their descriptors in heaps only the CPU sees. Depth is drawn to through a
/// 32-bit depth view and sampled through a 32-bit float one, of the same typeless texture.
/// </summary>
internal sealed unsafe class D3D12Views(ComPtr<ID3D12Device> device, IdTable<D3D12View> table) : IDisposable
{
    /// <summary>D3D12_DEFAULT_SHADER_4_COMPONENT_MAPPING: each channel read as itself.</summary>
    public const uint SameChannels = 0x1688;

    private readonly D3D12Descriptors _targets = new(device, DescriptorHeapType.Rtv);
    private readonly D3D12Descriptors _depths = new(device, DescriptorHeapType.Dsv);
    private readonly D3D12Descriptors _shaders = new(device, DescriptorHeapType.CbvSrvUav);

    /// <inheritdoc cref="GpuDevice.CreateView"/>
    public ViewId Create(TextureId id, D3D12Texture texture, in ViewDescription description)
    {
        var made = texture.Description;
        var (mips, layers) = description.CoverIn(made);
        var view = new D3D12View(texture.Resource, Target(texture, description, layers, readOnly: false))
        {
            Texture = id.Value,
            Shader = Shader(texture, description, mips, layers),
            ArrayShader = Plain(made, description, layers) ? Shader(texture, description with { Array = true }, mips, layers) : default,
            Storage = made.Usage.HasFlag(TextureUsage.Storage) ? Storage(texture, description, layers) : default,
            ReadOnlyTarget = texture.Depth ? Target(texture, description, layers, readOnly: true) : default,
            Depth = texture.Depth,
            Mip = description.BaseMip,
            Mips = mips,
            Layer = description.BaseLayer,
            Layers = layers,
            Width = Math.Max(made.Width >> description.BaseMip, 1),
            Height = Math.Max(made.Height >> description.BaseMip, 1),
        };
        int viewId = table.Add(view);
        texture.Views.Add(viewId);
        return new ViewId(viewId);
    }

    /// <summary>Forgets the views of <paramref name="texture"/>, which is going, and frees their descriptors.</summary>
    public void Remove(D3D12Texture texture)
    {
        foreach (int id in texture.Views)
        {
            var view = table[id];
            table.Remove(id);
            (view.Depth ? _depths : _targets).Free(view.Target);
            _depths.Free(view.ReadOnlyTarget);
            _shaders.Free(view.Shader);
            _shaders.Free(view.ArrayShader);
            _shaders.Free(view.Storage);
        }

        texture.Views.Clear();
    }

    public void Dispose()
    {
        _targets.Dispose();
        _depths.Dispose();
        _shaders.Dispose();
    }

    // The descriptor a render pass draws to the view's first mip through, for a texture drawn to.
    private CpuDescriptorHandle Target(D3D12Texture texture, in ViewDescription description, int layers, bool readOnly)
    {
        var made = texture.Description;
        if (!made.Usage.HasFlag(TextureUsage.RenderTarget))
        {
            return default;
        }

        var (mip, first, count) = ((uint)description.BaseMip, (uint)description.BaseLayer, (uint)layers);
        if (texture.Depth)
        {
            return DepthTarget(texture, (mip, first, count), Arrayed(description, layers), readOnly);
        }

        var target = new RenderTargetViewDesc { Format = texture.Format };
        if (made.Volume)
        {
            target.ViewDimension = RtvDimension.Texture3D;
            target.Anonymous.Texture3D = new Tex3DRtv(mip, 0, uint.MaxValue);
        }
        else
        {
            target.ViewDimension = RtvDimension.Texture2Darray;
            target.Anonymous.Texture2DArray = new Tex2DArrayRtv(mip, first, count, 0);
        }

        var rtv = _targets.Take();
        device.CreateRenderTargetView(texture.Resource, &target, rtv);
        return rtv;
    }

    // A depth texture's target reads its R32_TYPELESS memory as D32_FLOAT. A read-only one only tests.
    private CpuDescriptorHandle DepthTarget(D3D12Texture texture, (uint Mip, uint First, uint Count) cover, bool arrayed, bool readOnly)
    {
        var (mip, first, count) = cover;
        var depth = new DepthStencilViewDesc
        {
            Format = Format.FormatD32Float,
            Flags = readOnly ? DsvFlags.ReadOnlyDepth : DsvFlags.None,
        };
        if (arrayed)
        {
            depth.ViewDimension = DsvDimension.Texture2Darray;
            depth.Anonymous.Texture2DArray = new Tex2DArrayDsv(mip, first, count);
        }
        else
        {
            depth.ViewDimension = DsvDimension.Texture2D;
            depth.Anonymous.Texture2D = new Tex2DDsv(mip);
        }

        var handle = _depths.Take();
        device.CreateDepthStencilView(texture.Resource, &depth, handle);
        return handle;
    }

    // The descriptor shaders sample the view through, of the kind Vulkan's view of it would be.
    private CpuDescriptorHandle Shader(D3D12Texture texture, in ViewDescription description, int mips, int layers)
    {
        var made = texture.Description;
        var desc = new ShaderResourceViewDesc
        {
            Format = texture.Depth ? Format.FormatR32Float : texture.Format,
            Shader4ComponentMapping = SameChannels,
        };
        var (mip, count, first, cover) = ((uint)description.BaseMip, (uint)mips, (uint)description.BaseLayer, (uint)layers);
        if (made.Volume)
        {
            desc.ViewDimension = SrvDimension.Texture3D;
            desc.Anonymous.Texture3D = new Tex3DSrv(mip, count, 0);
        }
        else if (description.Cube && layers > 6)
        {
            desc.ViewDimension = SrvDimension.Texturecubearray;
            desc.Anonymous.TextureCubeArray = new TexcubeArraySrv(mip, count, first, cover / 6, 0);
        }
        else if (description.Cube)
        {
            desc.ViewDimension = SrvDimension.Texturecube;
            desc.Anonymous.TextureCube = new TexcubeSrv(mip, count, 0);
        }
        else if (Arrayed(description, layers))
        {
            desc.ViewDimension = SrvDimension.Texture2Darray;
            desc.Anonymous.Texture2DArray = new Tex2DArraySrv(mip, count, first, cover, 0, 0);
        }
        else
        {
            desc.ViewDimension = SrvDimension.Texture2D;
            desc.Anonymous.Texture2D = new Tex2DSrv(mip, count, 0, 0);
        }

        var handle = _shaders.Take();
        device.CreateShaderResourceView(texture.Resource, &desc, handle);
        return handle;
    }

    // Whether the view is a 2D array: more than one layer, one asked for as an array, or one layer past the first, as a
    // plain 2D view sees only layer 0.
    private static bool Arrayed(in ViewDescription description, int layers) =>
        layers > 1 || description.Array || description.BaseLayer > 0;

    // Whether shaders see the view as one 2D texture: not a volume, a cube or an array.
    private static bool Plain(in TextureDescription made, in ViewDescription description, int layers) =>
        !made.Volume && !description.Cube && !Arrayed(description, layers);

    // The descriptor compute writes the view's first mip through.
    private CpuDescriptorHandle Storage(D3D12Texture texture, in ViewDescription description, int layers)
    {
        var desc = new UnorderedAccessViewDesc { Format = texture.Format };
        var (mip, first, count) = ((uint)description.BaseMip, (uint)description.BaseLayer, (uint)layers);
        if (texture.Description.Volume)
        {
            desc.ViewDimension = UavDimension.Texture3D;
            desc.Anonymous.Texture3D = new Tex3DUav(mip, 0, uint.MaxValue);
        }
        else if (!Arrayed(description, layers))
        {
            // An image2D is a RWTexture2D, which an array's descriptor doesn't match.
            desc.ViewDimension = UavDimension.Texture2D;
            desc.Anonymous.Texture2D = new Tex2DUav(mip, 0);
        }
        else
        {
            desc.ViewDimension = UavDimension.Texture2Darray;
            desc.Anonymous.Texture2DArray = new Tex2DArrayUav(mip, first, count, 0);
        }

        var handle = _shaders.Take();
        device.CreateUnorderedAccessView(texture.Resource, default(ComPtr<ID3D12Resource>), &desc, handle);
        return handle;
    }
}
