using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Rendition.Vulkan;
using GpuSurface = Rendition.Gpu.GpuSurface;

namespace Rendition;

/// <summary>
/// What only the Vulkan backend has, for the code that does Vulkan-only work: baking, tracing, FSR, the allocator's
/// memory, idle waits and live shader reload; the validation count and memory budget are on <see cref="GpuDevice.Health"/>. <see cref="SceneStores.Vulkan"/> is null on any other backend, where
/// that work is off.
/// </summary>
internal sealed class VulkanParts(VulkanGpu gpu, bool ownsContext = true)
{
    /// <summary>
    /// Whether the context is this renderer's to dispose. An inner renderer's is the outer renderer's, which outlives
    /// it, so its going doesn't close the device either.
    /// </summary>
    public bool OwnsContext => ownsContext;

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

    /// <summary>How many times the CPU waited for the whole GPU to go idle.</summary>
    public int IdleWaits => Context.Waits.WaitIdleCount;

    /// <summary>
    /// A buffer that acceleration structure builds can read too, where the device can trace, as a mesh's vertices and
    /// indices are.
    /// </summary>
    public BufferId CreateTraceInput(in BufferDescription description) =>
        gpu.Bridge.CreateBuffer(description, GpuBuffer.TraceInput(Context));

    /// <summary>The window's swapchain, with <paramref name="framesInFlight"/> frames, at the window's size and vsync.</summary>
    public GpuSurface CreateSurface(int framesInFlight, (int Width, int Height, bool Vsync) window) =>
        new VulkanSurface(Context, gpu, framesInFlight, window);

    /// <summary>The device as a <see cref="GpuStart"/>, as another backend hands it to <see cref="SceneStores"/>.</summary>
    public GpuStart AsStart()
    {
        Context.Api.GetPhysicalDeviceProperties(Context.PhysicalDevice, out var properties);
        return new GpuStart(gpu, CreateSurface, (int)Math.Min(properties.Limits.MaxImageDimension2D, int.MaxValue))
        {
            CreateMaterialTable = () => new BindlessSet(gpu),
        };
    }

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
