using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Rendition.Vulkan;
using GpuSurface = Rendition.Gpu.GpuSurface;

namespace Rendition;

/// <summary>
/// What only the Vulkan backend has, for the code that does Vulkan-only work: baking, tracing, FSR, the GPU's memory
/// and waits, validation and live shader reload. <see cref="SceneStores.Vulkan"/> is null on any other backend, where
/// that work is off.
/// </summary>
internal sealed class VulkanParts(VulkanGpu gpu)
{
    /// <summary>The Vulkan device and what it can do.</summary>
    public VulkanContext Context => gpu.Bridge.Context;

    /// <summary>The GPU layer's Vulkan backend, for the raw handles behind its ids.</summary>
    public VulkanGpu Gpu => gpu;

    /// <summary>
    /// How many times <see cref="ReloadShaders"/> built a pipeline again, so what is baked with a pipeline, such as the
    /// grade's table, bakes again after a reload.
    /// </summary>
    public int ShaderReloads { get; private set; }

    /// <summary>The GPU memory the renderer's allocations use, and what the allocator reserved for them, in bytes.</summary>
    public (long Used, long Reserved) Memory => ((long)Context.Memory.UsedBytes, (long)Context.Memory.ReservedBytes);

    /// <summary>The device-local memory this process uses, how much the system lets it use, and the GPU's size.</summary>
    public GpuMemoryBudget Budget => Context.Memory.DeviceBudget();

    /// <summary>How many times the CPU waited for the whole GPU to go idle.</summary>
    public int IdleWaits => Context.Waits.WaitIdleCount;

    /// <summary>Vulkan validation messages so far. Always zero when validation is off.</summary>
    public int ValidationErrors => Context.Validation?.Errors ?? 0;

    /// <summary>
    /// A buffer that acceleration structure builds can read too, where the device can trace, as a mesh's vertices and
    /// indices are.
    /// </summary>
    public BufferId CreateTraceInput(in BufferDescription description) =>
        gpu.Bridge.CreateBuffer(description, GpuBuffer.TraceInput(Context));

    /// <summary>The window's swapchain, with <paramref name="framesInFlight"/> frames, at the window's size and vsync.</summary>
    public GpuSurface CreateSurface(int framesInFlight, (int Width, int Height, bool Vsync) window) =>
        new VulkanSurface(Context, gpu, framesInFlight, window);

    /// <inheritdoc cref="RendererAssets.ReloadShaders"/>
    public int ReloadShaders(IReadOnlySet<string> names)
    {
        int built = PipelineFactory.Reload(Context, names);
        if (built > 0)
        {
            ShaderReloads++;
        }

        return built;
    }
}
