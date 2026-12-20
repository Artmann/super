using Rendition.Gpu.D3D12;
using Silk.NET.Direct3D12;

namespace Super.Tests.GpuLayer;

/// <summary>What Direct3D 12 says a GPU below the floor lacks, which sends an automatic start on to another backend.</summary>
public sealed class D3D12FloorTests
{
    [Theory]
    [InlineData(ResourceBindingTier.Tier2, true, null)]
    [InlineData(ResourceBindingTier.Tier3, true, null)]
    [InlineData(ResourceBindingTier.Tier1, true, "This GPU's Direct3D 12 driver has resource binding tier 1; Super needs tier 2.")]
    [InlineData(ResourceBindingTier.Tier2, false,
        "This GPU's Direct3D 12 driver lacks TypedUAVLoadAdditionalFormats, reading images that shaders write, which Super needs.")]
    public void The_shortfall_names_what_the_gpu_lacks(ResourceBindingTier tier, bool typedLoads, string? expected)
    {
        Assert.Equal(expected, D3D12Start.Shortfall(tier, typedLoads));
    }
}
