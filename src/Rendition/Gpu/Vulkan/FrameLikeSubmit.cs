using Rendition.Vulkan;
using Silk.NET.Vulkan;

namespace Rendition.Gpu.Vulkan;

/// <summary>Work outside a frame that records like one, for the paths that draw before or between frames.</summary>
internal static class FrameLikeSubmit
{
    /// <summary>
    /// Records into one command buffer and runs it as a frame does: the GPU layer's writes made while it was recorded
    /// land first, then it runs, and this waits for both, which ends the reads asked for while it was recorded. Stalls
    /// the GPU.
    /// </summary>
    public static void SubmitLikeAFrame(this VulkanGpu layer, VulkanContext context, Action<CommandBuffer> record)
    {
        context.SubmitAndWait(cmd =>
        {
            record(cmd);
            // Its own submit, so it runs before the outer one, as a frame's writes run before the frame.
            layer.Bridge.FlushWrites();
        });
        layer.Bridge.FinishReads();
    }

    /// <summary>
    /// Records onto a command list and runs it as a frame does, as <see cref="SubmitLikeAFrame"/> does. Work the layer
    /// can't record yet goes through <see cref="NativeCommands.Native"/>, as it does in a frame. Stalls the GPU.
    /// </summary>
    public static void RecordLikeAFrame(this VulkanGpu layer, VulkanContext context, Action<CommandList> record) =>
        layer.SubmitLikeAFrame(context, cmd => layer.Bridge.Frames.RecordInto(cmd, record));
}
