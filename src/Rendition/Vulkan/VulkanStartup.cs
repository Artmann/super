using Silk.NET.Core.Native;
using Silk.NET.Vulkan;
using Silk.NET.Vulkan.Extensions.EXT;
using Silk.NET.Vulkan.Extensions.KHR;

namespace Rendition.Vulkan;

/// <summary>The first steps of starting Vulkan: the instance, then the GPU and the queue family to draw and present with.</summary>
internal static unsafe class VulkanStartup
{
    /// <summary>
    /// Makes the Vulkan context, turning the ways Vulkan fails to start on a machine (no library, instance, device or
    /// surface, or a GPU without what the renderer needs) into a <see cref="Gpu.GpuStartException"/>, so
    /// <see cref="GpuBackend.Auto"/> can try the next backend.
    /// </summary>
    public static VulkanContext Context(RendererOptions options)
    {
        try
        {
            return new VulkanContext(options);
        }
        catch (Exception e) when (e is InvalidOperationException or FileNotFoundException)
        {
            throw new Gpu.GpuStartException(e.Message, e);
        }
    }

    /// <summary>
    /// Makes the instance. <paramref name="surfaceCapabilities2"/> says whether it has what exclusive fullscreen needs
    /// (<see cref="ExclusiveFullscreen"/>).
    /// </summary>
    public static Instance CreateInstance(Vk api, RendererOptions options, bool validation, out bool surfaceCapabilities2)
    {
        var extensions = new List<string>(WindowSurfaces.Extensions(options.Surface));
        if (validation)
        {
            extensions.Add(ExtDebugUtils.ExtensionName);
        }

        surfaceCapabilities2 = ExclusiveFullscreen.AddInstanceExtension(api, extensions, options.Surface);

        var flags = Portability.AddInstanceExtension(api, extensions);
        bool settings = MoltenVkSettings.AddInstanceExtension(api, extensions);
        nint appName = SilkMarshal.StringToPtr("Rendition");
        nint extensionNames = SilkMarshal.StringArrayToPtr(extensions);
        nint layerNames = SilkMarshal.StringArrayToPtr([VulkanValidation.Layer]);

        var appInfo = new ApplicationInfo
        {
            SType = StructureType.ApplicationInfo,
            PApplicationName = (byte*)appName,
            PEngineName = (byte*)appName,
            ApiVersion = Vk.Version13,
        };
        var createInfo = new InstanceCreateInfo
        {
            SType = StructureType.InstanceCreateInfo,
            Flags = flags,
            PApplicationInfo = &appInfo,
            EnabledExtensionCount = (uint)extensions.Count,
            PpEnabledExtensionNames = (byte**)extensionNames,
            EnabledLayerCount = validation ? 1u : 0u,
            PpEnabledLayerNames = (byte**)layerNames,
        };

        MoltenVkSettings.CreateInstance(api, createInfo, settings, out Instance instance).Check();

        SilkMarshal.Free(layerNames);
        SilkMarshal.Free(extensionNames);
        SilkMarshal.Free(appName);
        return instance;
    }

    /// <summary>
    /// A GPU with Vulkan 1.3 and a queue family that can draw and present to <paramref name="surface"/>, preferring a
    /// discrete one, and that family.
    /// </summary>
    public static (PhysicalDevice, uint) PickPhysicalDevice(Vk api, Instance instance, KhrSurface surfaceApi, SurfaceKHR surface)
    {
        uint count = 0;
        api.EnumeratePhysicalDevices(instance, &count, null).Check();
        var devices = new PhysicalDevice[count];
        fixed (PhysicalDevice* ptr = devices)
        {
            api.EnumeratePhysicalDevices(instance, &count, ptr).Check();
        }

        PhysicalDevice? best = null;
        uint bestFamily = 0;
        foreach (var device in devices)
        {
            api.GetPhysicalDeviceProperties(device, out var properties);
            if (properties.ApiVersion < Vk.Version13 || FindQueueFamily(api, device, surfaceApi, surface) is not { } family)
            {
                continue;
            }

            if (best is null || properties.DeviceType == PhysicalDeviceType.DiscreteGpu)
            {
                best = device;
                bestFamily = family;
            }
        }

        return best is { } found
            ? (found, bestFamily)
            : throw new InvalidOperationException("No GPU supports Vulkan 1.3 with presentation.");
    }

    /// <summary>The GPU's name, kind and memory, as its driver reports them.</summary>
    public static GpuInfo Describe(VulkanContext context)
    {
        context.Api.GetPhysicalDeviceProperties(context.PhysicalDevice, out var properties);
        context.Api.GetPhysicalDeviceMemoryProperties(context.PhysicalDevice, out var memory);
        long largest = 0;
        for (int i = 0; i < memory.MemoryHeapCount; i++)
        {
            if ((memory.MemoryHeaps[i].Flags & MemoryHeapFlags.DeviceLocalBit) != 0)
            {
                largest = Math.Max(largest, (long)memory.MemoryHeaps[i].Size);
            }
        }

        var kind = properties.DeviceType switch
        {
            PhysicalDeviceType.DiscreteGpu => GpuKind.Discrete,
            PhysicalDeviceType.IntegratedGpu => GpuKind.Integrated,
            PhysicalDeviceType.VirtualGpu or PhysicalDeviceType.Cpu => GpuKind.Virtual,
            _ => GpuKind.Unknown,
        };
        string name = SilkMarshal.PtrToString((nint)properties.DeviceName) ?? "";
        return new GpuInfo(name, kind, largest, context.CanTrace, GpuBackend.Vulkan) { DriverVersion = DriverVersion(context) };
    }

    // In the driver's own words: each vendor packs the version number in the core properties its own way.
    private static string DriverVersion(VulkanContext context)
    {
        var driver = new PhysicalDeviceDriverProperties { SType = StructureType.PhysicalDeviceDriverProperties };
        var properties = new PhysicalDeviceProperties2 { SType = StructureType.PhysicalDeviceProperties2, PNext = &driver };
        context.Api.GetPhysicalDeviceProperties2(context.PhysicalDevice, &properties);
        return SilkMarshal.PtrToString((nint)driver.DriverInfo) ?? "";
    }

    private static uint? FindQueueFamily(Vk api, PhysicalDevice device, KhrSurface surfaceApi, SurfaceKHR surface)
    {
        uint count = 0;
        api.GetPhysicalDeviceQueueFamilyProperties(device, &count, null);
        var families = new QueueFamilyProperties[count];
        fixed (QueueFamilyProperties* ptr = families)
        {
            api.GetPhysicalDeviceQueueFamilyProperties(device, &count, ptr);
        }

        for (uint i = 0; i < count; i++)
        {
            surfaceApi.GetPhysicalDeviceSurfaceSupport(device, i, surface, out var canPresent).Check();
            if (canPresent && (families[i].QueueFlags & QueueFlags.GraphicsBit) != 0)
            {
                return i;
            }
        }

        return null;
    }
}
