using Silk.NET.Vulkan;

namespace Rendition;

/// <summary>The pipeline stage the frame's barriers still name most.</summary>
internal static class PassStages
{
    public const PipelineStageFlags2 ColorStage = PipelineStageFlags2.ColorAttachmentOutputBit;
}
