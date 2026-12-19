using Rendition.Vulkan;

namespace Rendition.Gpu.Vulkan;

/// <summary>What the validation layers reported and what the memory budget extension says, on Vulkan.</summary>
internal sealed class VulkanHealth(VulkanContext context) : GpuHealth
{
    public override int ValidationErrors => context.Validation?.Errors ?? 0;

    public override GpuMemoryBudget Memory => context.Memory.DeviceBudget();
}
