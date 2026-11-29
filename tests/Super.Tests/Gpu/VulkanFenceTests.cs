namespace Super.Tests.GpuLayer;

/// <summary>
/// Keeps Vulkan inside the files that are Vulkan-only for good, so the renderer can run on WebGPU: everything else
/// goes through the GPU layer.
/// </summary>
public class VulkanFenceTests
{
    private const string Vulkan = "Silk.NET.Vulkan";

    // Folders, ending in a slash, and files under src/Rendition that stay Vulkan: the layer's Vulkan backend, the
    // context, device, swapchain and validation, ray tracing and acceleration structures, baking, FSR, the bindless
    // table, the shared samplers' and layouts' raw handles, the probe test hooks, which sample the traced probes, the
    // bakers' raw view of the sky, the raw targets the bakers make, and the handles of the layer's targets
    // for the stages that still move them by hand, and the raw work the traced probes and the bake record on the probe
    // volume.
    private static readonly string[] VulkanOnly =
    [
        "Gpu/Vulkan/",
        "Baking/",
        "BakeSlicer.cs",
        "KitHandles.cs",
        "Passes/FsrPass.cs",
        "Passes/ProbeTracePass.cs",
        "Passes/TraceDebugPass.cs",
        "PreparedBakers.cs",
        "ProbeTestHooks.cs",
        "Vulkan/BindlessSlots.cs",
        "Vulkan/BottomLevels.cs",
        "Vulkan/Descriptors.cs",
        "Vulkan/Fsr.cs",
        "Vulkan/GpuBuffer.cs",
        "Vulkan/GpuMemory.cs",
        "Vulkan/GpuWaits.cs",
        "Vulkan/GpuWorkCounter.cs",
        "Vulkan/ImageTransition.cs",
        "Vulkan/PipelineFactory.cs",
        "Vulkan/ProbeVolumeTraces.cs",
        "Vulkan/Portability.cs",
        "Vulkan/RawTarget.cs",
        "Vulkan/RayTracing.cs",
        "Vulkan/RayTracingSupport.cs",
        "Vulkan/ResourceTable.cs",
        "Vulkan/StructureBuilder.cs",
        "Vulkan/TargetHandles.cs",
        "Vulkan/Swapchain.cs",
        "Vulkan/TopLevelPool.cs",
        "Vulkan/TopLevelStructure.cs",
        "Vulkan/TraceEncoding.cs",
        "Vulkan/TraceScene.cs",
        "Vulkan/VulkanContext.cs",
        "Vulkan/VulkanDevice.cs",
        "Vulkan/VulkanExtensions.cs",
        "Vulkan/VulkanStartup.cs",
        "Vulkan/VulkanValidation.cs",
        "Vulkan/WindowSurfaces.cs",
        "VulkanLibrary.cs",
    ];

    [Fact]
    public void Only_the_listed_files_use_Vulkan()
    {
        var unlisted = FilesUsingVulkan().Where(file => !IsVulkanOnly(file)).ToList();

        Assert.True(unlisted.Count == 0,
            $"These files use {Vulkan} but are not Vulkan-only: {string.Join(", ", unlisted)}. " +
            "Use the GPU layer instead.");
    }

    private static bool IsVulkanOnly(string file) =>
        VulkanOnly.Any(entry => entry.EndsWith('/') ? file.StartsWith(entry, StringComparison.Ordinal) : file == entry);

    // Every source file under src/Rendition that names Vulkan, as a path from there with forward slashes.
    private static List<string> FilesUsingVulkan()
    {
        string root = Path.Combine(RepoRoot(), "src", "Rendition");
        return Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
            .Where(file => !file.StartsWith("bin/", StringComparison.Ordinal) && !file.StartsWith("obj/", StringComparison.Ordinal))
            .Where(file => File.ReadAllText(Path.Combine(root, file)).Contains(Vulkan, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    private static string RepoRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "src", "Rendition", "Rendition.csproj")))
            {
                return folder.FullName;
            }
        }

        throw new DirectoryNotFoundException("No folder above the tests holds src/Rendition/Rendition.csproj.");
    }
}
