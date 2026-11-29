using System.Runtime.Versioning;

namespace Rendition.Gpu.Web;

/// <summary>
/// The samplers made in the page. Besides the ones the renderer asks for, the web shaders read through samplers they
/// share by name, which are made here the way the Vulkan renderer makes each.
/// </summary>
[SupportedOSPlatform("browser")]
internal sealed class WebSamplers(Func<int> nextId)
{
    /// <summary>A sampler as <paramref name="description"/> says, filtering up to <paramref name="anisotropy"/> samples.</summary>
    public SamplerId Create(in SamplerDescription description, int anisotropy = 1)
    {
        int id = nextId();
        WebCalls.CreateSampler(id, description.Filter == SamplerFilter.Linear, description.Address == SamplerAddress.Repeat,
            description.Mipmapped, description.Compare, anisotropy);
        return new SamplerId(id);
    }

    /// <summary>The shared samplers, by the name the web shaders give each.</summary>
    public Dictionary<string, SamplerId> CreateShared()
    {
        var clampMips = new SamplerDescription(SamplerFilter.Linear, Mipmapped: true);
        var linear = new SamplerDescription(SamplerFilter.Linear);
        var material = new SamplerDescription(SamplerFilter.Linear, SamplerAddress.Repeat, Mipmapped: true);
        return new Dictionary<string, SamplerId>
        {
            ["nearestSampler"] = Create(new SamplerDescription(SamplerFilter.Nearest)),
            ["mipSampler"] = Create(clampMips),
            ["shadowSampler"] = Create(new SamplerDescription(SamplerFilter.Linear, Compare: true)),
            ["lightmapSampler"] = Create(linear),
            ["bakedProbeSampler"] = Create(linear),
            ["materialSampler"] = Create(material, 16),
            ["maskSampler"] = Create(material, 16),
            ["occlusionSampler"] = Create(clampMips),
        };
    }
}
