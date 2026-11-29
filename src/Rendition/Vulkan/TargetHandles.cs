using Rendition.Gpu.Vulkan;
using Silk.NET.Vulkan;

namespace Rendition.Vulkan;

/// <summary>
/// A <see cref="RenderTarget"/>'s raw Vulkan handles, for the stages that still move its texture by hand, FSR, which
/// is AMD's code, and the trace debug view. They go as those stages move to the GPU layer.
/// </summary>
internal static class TargetHandles
{
    /// <summary>The target's image.</summary>
    public static Image Image(this RenderTarget target) => ((VulkanGpu)target.Gpu).Bridge.ImageOf(target.Texture);

    /// <summary>The target's view of every layer and mip.</summary>
    public static ImageView View(this RenderTarget target) => ((VulkanGpu)target.Gpu).Bridge.HandleOf(target.Id);
}
