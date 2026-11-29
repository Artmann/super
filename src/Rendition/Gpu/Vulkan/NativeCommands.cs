using Silk.NET.Vulkan;

namespace Rendition.Gpu.Vulkan;

/// <summary>
/// Reaches the frame's command buffer from its command list, for work the layer can't record yet. See
/// <see cref="VulkanFrames.Native"/>.
/// </summary>
internal static class NativeCommands
{
    /// <summary>Plays what the frame's list holds so far and returns its command buffer. Call it between passes.</summary>
    public static CommandBuffer Native(this VulkanGpu gpu, CommandList list) => gpu.Bridge.Frames.Native(list);
}
