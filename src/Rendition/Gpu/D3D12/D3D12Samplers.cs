using Silk.NET.Direct3D12;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// The layer's samplers on Direct3D 12. A sampler is only a description until a bind group writes it into a heap the
/// shaders see, so each kind is kept once, and asking for it again gives the same id.
/// </summary>
internal sealed class D3D12Samplers
{
    private readonly IdTable<SamplerDesc> _samplers = new();
    private readonly Dictionary<SamplerDescription, SamplerId> _made = [];

    /// <summary>The sampler's description, which a bind group writes into the sampler heap.</summary>
    public SamplerDesc this[SamplerId id] => _samplers[id.Value];

    /// <inheritdoc cref="GpuDevice.CreateSampler"/>
    public SamplerId Create(in SamplerDescription description)
    {
        if (_made.TryGetValue(description, out var made))
        {
            return made;
        }

        var id = new SamplerId(_samplers.Add(Describe(description)));
        _made[description] = id;
        return id;
    }

    // As the Vulkan backend's: one filter for texels and mips, the edge or a tile past the edges, every mip or only the
    // first, and a compare sampler that reads depth as lit when it is at least as near the light, since depth is reversed.
    private static SamplerDesc Describe(in SamplerDescription description)
    {
        bool linear = description.Filter == SamplerFilter.Linear;
        var filter = (linear, description.Compare) switch
        {
            (true, true) => Filter.ComparisonMinMagMipLinear,
            (true, false) => Filter.MinMagMipLinear,
            (false, true) => Filter.ComparisonMinMagMipPoint,
            (false, false) => Filter.MinMagMipPoint,
        };
        var address = description.Address == SamplerAddress.Repeat ? TextureAddressMode.Wrap : TextureAddressMode.Clamp;
        return new SamplerDesc
        {
            Filter = filter,
            AddressU = address,
            AddressV = address,
            AddressW = address,
            MaxAnisotropy = 1,
            ComparisonFunc = description.Compare ? ComparisonFunc.GreaterEqual : ComparisonFunc.Never,
            MinLOD = 0,
            MaxLOD = description.Mipmapped ? float.MaxValue : 0,
        };
    }
}
