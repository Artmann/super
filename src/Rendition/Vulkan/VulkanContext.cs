using Silk.NET.Vulkan;
using Silk.NET.Vulkan.Extensions.KHR;

namespace Rendition.Vulkan;

/// <summary>Owns the Vulkan instance, device and queue that everything else builds on.</summary>
internal sealed unsafe class VulkanContext : IDisposable
{
    public readonly Vk Api = VulkanLibrary.CreateApi();
    public readonly Instance Instance;
    public readonly PhysicalDevice PhysicalDevice;
    public readonly Device Device;
    public readonly Queue Queue;
    public readonly uint QueueFamily;
    public readonly SurfaceKHR Surface;
    public readonly KhrSurface SurfaceApi;
    public readonly KhrSwapchain SwapchainApi;

    /// <summary>What a swapchain takes its monitor through, or null without the extension or a window on Windows.</summary>
    public readonly ExclusiveAccess? Exclusive;

    /// <summary>The validation layer's messages while it is on, so libraries such as FSR can check their own work too; null when it's off.</summary>
    public readonly VulkanValidation? Validation;

    /// <summary>The one-off work the CPU waits for, and how often it has waited.</summary>
    public readonly GpuWaits Waits;

    /// <summary>Owns every byte of device memory. Set once the device exists.</summary>
    public readonly GpuMemory Memory;

    /// <summary>What every pipeline is built through: the driver's cache, and with live shaders every pipeline so far.</summary>
    public readonly PipelineStore Pipelines;

    /// <summary>
    /// Makes the instance, the window's surface and the device. When that throws, what was made is freed first, as a
    /// machine Vulkan can't start on may still draw with another backend.
    /// </summary>
    public VulkanContext(RendererOptions options)
    {
        try
        {
            bool validation = options.EnableValidation && VulkanValidation.Require(Api);
            Instance = VulkanStartup.CreateInstance(Api, options, validation, out bool surfaceCapabilities2);
            Validation = validation ? new VulkanValidation(Api, Instance) : null;
            if (!Api.TryGetInstanceExtension(Instance, out SurfaceApi!))
            {
                throw new InvalidOperationException("VK_KHR_surface is not available.");
            }

            Surface = WindowSurfaces.Create(Api, Instance, options.Surface);
            (PhysicalDevice, QueueFamily) = VulkanStartup.PickPhysicalDevice(Api, Instance, SurfaceApi, Surface);
            if (options.GpuPriority == GpuPriority.High)
            {
                // Drivers such as NVIDIA's refuse the queue's priority below to a process without special rights, so on
                // Windows the process asks the GPU scheduler too, which any process may.
                GpuProcessPriority.Set(GpuProcessPriority.High);
            }

            Device = new VulkanDevice(Api, PhysicalDevice).Create(QueueFamily, (options.DisableRayTracing, options.DisableMultiview), options.GpuPriority,
                surfaceCapabilities2, out var abilities);
            Abilities = abilities;
            Api.GetDeviceQueue(Device, QueueFamily, 0, out Queue);
            if (!Api.TryGetDeviceExtension(Instance, Device, out SwapchainApi!))
            {
                throw new InvalidOperationException("VK_KHR_swapchain is not available.");
            }

            Exclusive = ExclusiveFullscreen.Open(Api, Instance, Device, abilities.ExclusiveFullscreen, options.Surface);
            Waits = new GpuWaits(Api, Device, Queue, QueueFamily);
            Memory = new GpuMemory(Api, PhysicalDevice, Device, CanTrace, abilities);
            Pipelines = new PipelineStore(Api, PhysicalDevice, Device, options.PipelineCacheFile, options.LiveShaders);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>What the device was made with beyond what every GPU the renderer runs on has.</summary>
    public DeviceAbilities Abilities { get; }

    /// <summary>Whether the device was made with ray queries on: the three extensions and the features they need.</summary>
    public bool CanTrace => Abilities.CanTrace;

    /// <summary>Waits until the GPU has finished everything it was given. Not for use during a frame.</summary>
    public void WaitIdle() => Waits.WaitIdle();

    /// <summary>Records and runs one-off GPU work, then waits for it. Not for use during a frame.</summary>
    public void SubmitAndWait(Action<CommandBuffer> record) => Waits.SubmitAndWait(record);

    /// <summary>Frees what has been made, which is everything once the constructor has finished, and less when it threw.</summary>
    public void Dispose()
    {
        Pipelines?.Dispose();
        Memory?.Dispose();
        Waits?.Dispose();
        if (Device.Handle != 0)
        {
            Api.DestroyDevice(Device, null);
        }

        if (Surface.Handle != 0)
        {
            SurfaceApi.DestroySurface(Instance, Surface, null);
        }

        Validation?.Dispose();
        if (Instance.Handle != 0)
        {
            Api.DestroyInstance(Instance, null);
        }

        Api.Dispose();
    }
}
