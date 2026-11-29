using Silk.NET.Vulkan;

namespace Rendition.Gpu.Vulkan;

/// <summary>Sizes across the layer's edge: the layer's <see cref="GpuExtent"/> and Vulkan's <see cref="Extent2D"/>.</summary>
internal static class VulkanExtents
{
    public static Extent2D ToVulkan(this GpuExtent extent) => new(extent.Width, extent.Height);

    public static GpuExtent ToGpu(this Extent2D extent) => new(extent.Width, extent.Height);
}
