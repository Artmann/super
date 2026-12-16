using Rendition.Vulkan;
using Silk.NET.Direct3D12;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// The material table on Direct3D 12. Its textures and texture arrays are the heaps' runs that the arrays without a size
/// at spaces 16 and 17 read (see <see cref="D3D12Heaps"/>): each slot is a texture's view and, beside it in the sampler
/// heap, the sampler its kind picks. Its group holds only the materials' buffer, as the runs are bound with every
/// pipeline that reads them. The runs belong to the device, so it has one table at a time. See "Direct3D 12" in
/// docs/design/gpu-layer.md.
/// </summary>
internal sealed class D3D12MaterialTable : IMaterialTable
{
    private const ShaderStages Stages = ShaderStages.Vertex | ShaderStages.Fragment | ShaderStages.Compute;

    private readonly D3D12Gpu _gpu;
    private readonly GroupLayoutId _layout;
    private BindGroupId _group;

    public D3D12MaterialTable(D3D12Gpu gpu)
    {
        _gpu = gpu;
        // The arrays have no size, so the layout leaves them out but still answers for them when a pipeline borrows it.
        _layout = gpu.CreateGroupLayout(
        [
            new GroupEntry("textures", 0, ResourceKind.ImageWithSampler, Stages, Count: 0),
            new GroupEntry("Materials", 1, ResourceKind.StorageBuffer, Stages),
            new GroupEntry("textureArrays", 2, ResourceKind.ImageWithSampler, Stages, Count: 0),
        ]);
    }

    public uint MaxTextures => D3D12Heaps.TableSize;

    public (GroupLayoutId Layout, BindGroupId Group) Group => (_layout, _group);

    public void WriteTexture(uint binding, int slot, GpuTexture texture, SamplerKind sampler)
    {
        var heaps = _gpu.Native.Resources.Heaps;
        var run = binding == 2 ? heaps.Arrays : heaps.Table;
        heaps.Slots.Copy(run.Resource + slot, _gpu.Native.Views[texture.WholeView.Value].Shader);
        heaps.Samplers.Write(run.Sampler + slot, Describe(sampler, texture.Filter == TextureFilter.Nearest));
    }

    public void WriteMaterials(BufferId buffer) => _group = _gpu.CreateBindGroup(_layout, [Bind.Buffer("Materials", buffer)]);

    public void Dispose()
    {
        if (_group.Value != 0)
        {
            _gpu.Destroy(_group);
        }

        _gpu.Destroy(_layout);
    }

    // As the Vulkan table's samplers: trilinear and anisotropic, or the nearest texel of the top mip for a slot read
    // nearest or a texture made to be, repeating or clamped to the edges.
    private static SamplerDesc Describe(SamplerKind kind, bool nearestTexture)
    {
        bool nearest = kind == SamplerKind.Nearest || nearestTexture;
        var address = kind == SamplerKind.Clamp ? TextureAddressMode.Clamp : TextureAddressMode.Wrap;
        return new SamplerDesc
        {
            Filter = nearest ? Filter.MinMagMipPoint : Filter.Anisotropic,
            AddressU = address,
            AddressV = address,
            AddressW = address,
            MaxAnisotropy = nearest ? 1u : 16u,
            ComparisonFunc = ComparisonFunc.Never,
            MinLOD = 0,
            MaxLOD = nearest ? 0 : float.MaxValue,
        };
    }
}
