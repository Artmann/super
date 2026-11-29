using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Silk.NET.Vulkan;

namespace Rendition;

/// <summary>
/// The raw Vulkan handles of <see cref="DescriptorKit"/>'s samplers, layouts and views, for the passes that write
/// their sets themselves: the ray-traced probes and their debug view, the probe test hooks, and the passes still to
/// move onto the GPU layer.
/// </summary>
internal static class KitHandles
{
    /// <summary>The raw handle of a layer view.</summary>
    public static ImageView Raw(this DescriptorKit kit, ViewId view) => ((VulkanGpu)kit.Gpu).Bridge.HandleOf(view);

    /// <summary>The raw handle of a layer sampler.</summary>
    public static Sampler Raw(this DescriptorKit kit, SamplerId sampler) => ((VulkanGpu)kit.Gpu).Bridge.HandleOf(sampler);

    /// <summary>The frame group's set layout, for sets and pipelines made outside the layer.</summary>
    public static DescriptorSetLayout FrameSetLayout(this DescriptorKit kit) => ((VulkanGpu)kit.Gpu).Bridge.SetLayoutOf(kit.FrameGroup);
}
