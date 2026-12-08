using System.Text.RegularExpressions;

namespace Super.Tests.GpuLayer;

/// <summary>
/// Keeps Vulkan inside the files that are Vulkan-only for good, so the renderer can run on WebGPU: everything else
/// goes through the GPU layer.
/// </summary>
public class VulkanFenceTests
{
    private const string Vulkan = "Silk.NET.Vulkan";

    // Folders, ending in a slash, and files under src/Rendition that stay Vulkan: the layer's Vulkan backend, the
    // context, device, swapchain, exclusive fullscreen and validation, ray tracing and acceleration structures, baking, FSR, the bindless
    // table, the shared samplers' and layouts' raw handles, the probe test hooks, which sample the traced probes, the
    // bakers' raw view of the sky, the raw targets the bakers make, and the handles of the layer's targets
    // for the stages that still move them by hand, and the raw work the traced probes and the bake record on the probe
    // volume, and the bake jobs, which hand the bakers the Vulkan device.
    private static readonly string[] VulkanOnly =
    [
        "Gpu/Vulkan/",
        "Baking/",
        "BakeJobs.cs",
        "BakeSlicer.cs",
        "KitHandles.cs",
        "Passes/FsrPass.cs",
        "Passes/ProbeTracePass.cs",
        "Passes/TraceDebugPass.cs",
        "PreparedBakers.cs",
        "ProbeTestHooks.cs",
        "Vulkan/BindlessSet.cs",
        "Vulkan/BottomLevels.cs",
        "Vulkan/Descriptors.cs",
        "Vulkan/ExclusiveFullscreen.cs",
        "Vulkan/Fsr.cs",
        "Vulkan/GpuBuffer.cs",
        "Vulkan/GpuMemory.cs",
        "Vulkan/GpuWaits.cs",
        "Vulkan/GpuWorkCounter.cs",
        "Vulkan/ImageTransition.cs",
        "Vulkan/MeshBuffers.cs",
        "Vulkan/PipelineFactory.cs",
        "Vulkan/PipelineStore.cs",
        "Vulkan/ProbeVolumeTraces.cs",
        "Vulkan/Portability.cs",
        "Vulkan/RawTarget.cs",
        "Vulkan/RayTracing.cs",
        "Vulkan/RayTracingSupport.cs",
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

    // The files outside the Vulkan-only ones that may name the Vulkan device: the ones that make it and hand the rest
    // of the renderer a GpuDevice and the Vulkan-only parts.
    private static readonly string[] MakesTheDevice = ["SceneStores.cs", "VulkanParts.cs"];

    [Fact]
    public void Only_the_listed_files_name_the_Vulkan_device()
    {
        var device = new Regex(@"\b(VulkanGpu|VulkanContext)\b");
        var unlisted = SourceFiles()
            .Where(file => !IsVulkanOnly(file) && !MakesTheDevice.Contains(file))
            .Where(file => device.IsMatch(Text(file)))
            .ToList();

        Assert.True(unlisted.Count == 0,
            $"These files name VulkanGpu or VulkanContext but are not Vulkan-only: {string.Join(", ", unlisted)}. " +
            "Take a GpuDevice, and VulkanParts for work only Vulkan does.");
    }

    private static bool IsVulkanOnly(string file) =>
        VulkanOnly.Any(entry => entry.EndsWith('/') ? file.StartsWith(entry, StringComparison.Ordinal) : file == entry);

    // Every source file under src/Rendition that names Vulkan, as a path from there with forward slashes.
    private static List<string> FilesUsingVulkan() =>
        SourceFiles().Where(file => Text(file).Contains(Vulkan, StringComparison.Ordinal)).ToList();

    // Every source file under src/Rendition, as a path from there with forward slashes.
    private static List<string> SourceFiles() =>
        Directory.EnumerateFiles(Root, "*.cs", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(Root, path).Replace('\\', '/'))
            .Where(file => !file.StartsWith("bin/", StringComparison.Ordinal) && !file.StartsWith("obj/", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToList();

    private static string Text(string file) => File.ReadAllText(Path.Combine(Root, file));

    private static readonly string Root = Path.Combine(RepoRoot(), "src", "Rendition");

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
