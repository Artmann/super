namespace Super.Tests.GpuLayer;

/// <summary>
/// Keeps Vulkan inside the files that are Vulkan-only for good, so the renderer can run on WebGPU. Files that still
/// use Vulkan because they haven't moved to the GPU layer yet are listed in <see cref="NotYetMoved"/>, which only
/// shrinks: a file there that no longer uses Vulkan fails too, so it comes off the list.
/// </summary>
public class VulkanFenceTests
{
    private const string Vulkan = "Silk.NET.Vulkan";

    // Folders, ending in a slash, and files under src/Rendition that stay Vulkan: the layer's Vulkan backend, the
    // context, device, swapchain and validation, ray tracing and acceleration structures, baking, FSR, the bindless
    // table, the probe test hooks, which sample the traced probes, and the bakers' raw view of the sky.
    private static readonly string[] VulkanOnly =
    [
        "Gpu/Vulkan/",
        "Baking/",
        "BakeSlicer.cs",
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
        "Vulkan/Portability.cs",
        "Vulkan/RayTracing.cs",
        "Vulkan/RayTracingSupport.cs",
        "Vulkan/ResourceTable.cs",
        "Vulkan/StructureBuilder.cs",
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

    // Files that still use Vulkan until stage 1g moves them onto the GPU layer. See the plan's stage 1g.
    private static readonly string[] NotYetMoved =
    [
        "BlendStage.cs",
        "CloudStage.cs",
        "DescriptorKit.cs",
        "EnvironmentSky.cs",
        "FinishStage.cs",
        "FogStage.cs",
        "FrameDrawer.cs",
        "FramePresenter.cs",
        "FrameRecorder.cs",
        "FrameReflectionCapture.cs",
        "FrameSlot.cs",
        "FrameSlots.cs",
        "FrameStages.cs",
        "FrameTargets.cs",
        "GrassPipelines.cs",
        "GrassStage.cs",
        "GrassTargets.cs",
        "HeldPicture.cs",
        "HistoryCopier.cs",
        "ImageSets.cs",
        "LightProbes.cs",
        "LightShadowTiles.cs",
        "LightingStage.cs",
        "LocalLightShadows.cs",
        "MirrorPipeline.cs",
        "MirrorTargets.cs",
        "OcclusionStage.cs",
        "OpaqueStage.cs",
        "PassStages.cs",
        "Passes/BloomPass.cs",
        "Passes/DecalPass.cs",
        "Passes/DepthOfFieldPass.cs",
        "Passes/DepthOfFieldSets.cs",
        "Passes/FinishPass.cs",
        "Passes/GBuffer.cs",
        "Passes/GBufferPass.cs",
        "Passes/GridOverlayPass.cs",
        "Passes/LensFlareDraw.cs",
        "Passes/LensFlarePass.cs",
        "Passes/LensFlareVisibility.cs",
        "Passes/LinePass.cs",
        "Passes/LitCaptureSet.cs",
        "Passes/MipDraws.cs",
        "Passes/OcclusionTargets.cs",
        "Passes/OverlayPass.cs",
        "Passes/PaintFilter.cs",
        "Passes/PaintPass.cs",
        "Passes/ParticlePass.cs",
        "Passes/PictureTargets.cs",
        "Passes/ProbeCapturePass.cs",
        "Passes/ProbeDebugPass.cs",
        "Passes/ProbeSunShadow.cs",
        "Passes/ReflectionCaptureCube.cs",
        "Passes/ReflectionCapturePass.cs",
        "Passes/SceneDraws.cs",
        "Passes/SceneList.cs",
        "Passes/SceneMarks.cs",
        "Passes/ShadowPass.cs",
        "Passes/SkySh.cs",
        "Passes/TonemapPass.cs",
        "Passes/TransparentPass.cs",
        "Passes/TransparentRuns.cs",
        "Passes/TransparentTargets.cs",
        "PlanarStage.cs",
        "PostStage.cs",
        "ProbeBatch.cs",
        "ResolveStage.cs",
        "SceneLighting.cs",
        "SceneStores.cs",
        "SunShadows.cs",
        "TargetDescriptors.cs",
        "Vulkan/CellVolume.cs",
        "Vulkan/CloudNoise.cs",
        "Vulkan/CloudPasses.cs",
        "Vulkan/CloudTargets.cs",
        "Vulkan/ColorLuts.cs",
        "Vulkan/CubeCentres.cs",
        "Vulkan/CubeShader.cs",
        "Vulkan/EnvironmentCube.cs",
        "Vulkan/EnvironmentFlat.cs",
        "Vulkan/EnvironmentMap.cs",
        "Vulkan/EnvironmentPrefilter.cs",
        "Vulkan/EnvironmentUniforms.cs",
        "Vulkan/ExposureMeter.cs",
        "Vulkan/FogGrid.cs",
        "Vulkan/FogInjectSets.cs",
        "Vulkan/FogVolumeBuffers.cs",
        "Vulkan/GpuTexture.cs",
        "Vulkan/GpuTimer.cs",
        "Vulkan/GradeLut.cs",
        "Vulkan/InstanceBuffer.cs",
        "Vulkan/MaterialTable.cs",
        "Vulkan/ProbeCubes.cs",
        "Vulkan/ProbeFaces.cs",
        "Vulkan/ProbeVolume.cs",
        "Vulkan/ProbeVolumeAtlases.cs",
        "Vulkan/ProbeVolumePasses.cs",
        "Vulkan/ReflectionFilter.cs",
        "Vulkan/ReflectionProbes.cs",
        "Vulkan/RenderTarget.cs",
        "Vulkan/SkyAtmosphere.cs",
        "Vulkan/VolumetricFogVolume.cs",
    ];

    [Fact]
    public void Only_the_listed_files_use_Vulkan()
    {
        var unlisted = FilesUsingVulkan().Where(file => !IsVulkanOnly(file) && !NotYetMoved.Contains(file)).ToList();

        Assert.True(unlisted.Count == 0,
            $"These files use {Vulkan} but are neither Vulkan-only nor waiting to move: {string.Join(", ", unlisted)}. " +
            "Use the GPU layer instead.");
    }

    [Fact]
    public void Every_file_not_yet_moved_still_uses_Vulkan()
    {
        var moved = NotYetMoved.Except(FilesUsingVulkan()).ToList();

        Assert.True(moved.Count == 0,
            $"These files no longer use {Vulkan} (or are gone): {string.Join(", ", moved)}. Take them off NotYetMoved.");
    }

    [Fact]
    public void No_file_is_both_Vulkan_only_and_waiting_to_move()
    {
        Assert.DoesNotContain(NotYetMoved, IsVulkanOnly);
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
