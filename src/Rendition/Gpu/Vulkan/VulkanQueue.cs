using Rendition.Vulkan;

namespace Rendition.Gpu.Vulkan;

/// <summary>The queue on Vulkan: frames go through the bridge's frame ring, and one-off work runs as a frame does and waits.</summary>
internal sealed class VulkanQueue(VulkanContext context, VulkanGpu gpu) : GpuQueue
{
    public override void WaitIdle() => context.WaitIdle();

    public override void SubmitNow(Action<CommandList> record) => gpu.RecordLikeAFrame(context, record);

    public override void Flush() => gpu.Bridge.FlushWrites();

    public override void DropWrites(TextureId texture) => gpu.Bridge.DropWrites(texture);

    public override void DropWrites(BufferId buffer) => gpu.Bridge.DropWrites(buffer);

    public override void WaitFrame(int slot) => gpu.Bridge.Frames.Wait(slot);

    public override CommandList BeginFrame(int slot, List<IDisposable> retire) => gpu.Bridge.Frames.Begin(slot, retire);

    public override void SubmitFrame(int slot, List<IDisposable> retire, GpuSurface surface)
    {
        // A texture is there to draw into already and is never presented, so its frame waits for and signals nothing.
        if (surface is TextureSurface)
        {
            gpu.Bridge.Frames.Submit(slot, retire, default);
            return;
        }

        var window = surface as VulkanSurface ?? throw new ArgumentException("A Vulkan frame draws into a VulkanSurface.", nameof(surface));
        gpu.Bridge.Frames.Submit(slot, retire, (window.ImageAvailable, window.RenderFinished));
    }
}
