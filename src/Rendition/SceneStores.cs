using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// The renderer's long-lived stores, which its assets, bakes and frames all share: the device, the settings, the
/// meshes, the bindless textures and materials, what waits to be freed or uploaded, the frame slots and the
/// structures rays are traced through.
/// </summary>
internal sealed class SceneStores
{
    /// <summary>
    /// Makes the stores on <paramref name="start"/>'s device, made by <see cref="GpuStarter"/>, or on the device
    /// <see cref="RendererSurface"/> brings, or otherwise on a Vulkan device made here.
    /// </summary>
    /// <exception cref="GpuStartException">When Vulkan can't make an instance, a device or a surface.</exception>
    public SceneStores(RendererOptions options, GpuStart? start = null)
    {
        Settings = new RenderSettings(options);
        start ??= options.Surface.Start;

        // A device made outside Vulkan has none of Vulkan's parts: no bakes, tracing or FSR, and maybe no material table.
        // An inner renderer's target brings the device of the renderer that made it, which this one draws on through a layer of its own.
        var context = start is not null ? null : options.Surface.Target?.Context ?? VulkanContextFor(options);
        try
        {
            Vulkan = context is null ? null : new VulkanParts(new VulkanGpu(context), ownsContext: options.Surface.Target is null);
            start ??= Vulkan!.AsStart();
            Gpu = start.Device;
            MaxImageSize = start.MaxImageSize;
            CreateSurface = options.Surface.Target is { } texture ? (_, _) => new TextureSurface(Vulkan!.Gpu, texture, options.Surface.Remake!) : start.CreateSurface;
            Kit = new DescriptorKit(Gpu);
            Frames = new FrameSlots(Kit, Gpu);
            Resources = new ResourceTable(Gpu, start.CreateMaterialTable?.Invoke());
            Retired = new RetiredResources(Ring, Meshes, Resources);
            if (Vulkan is { Context.CanTrace: true } vulkan)
            {
                Tracing = new RayTracing(vulkan.Context, Resources, (MeshFor, vulkan.Gpu.Bridge.Writing),
                    (AfterSubmitted: structure => Retired.AfterLastSubmitted.FreedOthers.Add(structure),
                    AfterRecorded: used => Retired.AfterRecording.FreedOthers.Add(used)));
            }
        }
        catch (Exception e) when (context is not null)
        {
            // What was made goes, newest first, so a Vulkan that fails while making its stores leaves nothing behind
            // for the fallback.
            Tracing?.Dispose();
            DisposeStores();
            (options.Surface.Target is null ? context : null)?.Dispose();
            if (e is InvalidOperationException)
            {
                throw new GpuStartException($"Vulkan couldn't make its stores: {e.Message}", e);
            }

            throw;
        }
    }

    /// <summary>
    /// Vulkan's context, or in a browser, which has no Vulkan, an exception saying so. The browser is checked where
    /// Vulkan is made, as a browser build knows the answer at build time and its trimmer then drops Vulkan.
    /// </summary>
    private static VulkanContext VulkanContextFor(RendererOptions options) => OperatingSystem.IsBrowser()
        ? throw new PlatformNotSupportedException(
            "A browser has no Vulkan. Make the renderer with RendererSurface.Canvas(), which draws through WebGPU.")
        : VulkanStartup.Context(options);

    /// <summary>What only Vulkan has, such as the context, for baking, tracing and FSR, or null on another backend.</summary>
    public VulkanParts? Vulkan { get; }

    /// <summary>Makes the surface frames are presented to, with the frames in flight and the window's size and vsync.</summary>
    public Func<int, (int Width, int Height, bool Vsync), Gpu.GpuSurface> CreateSurface { get; }

    /// <summary>How the renderer draws: the quality and cost settings that take effect on the next frame.</summary>
    public RenderSettings Settings { get; }

    /// <summary>The largest image side the device can make, which the scene is shrunk to fit.</summary>
    public int MaxImageSize { get; }

    /// <summary>Which frame slot is being drawn, and which the GPU may still be reading.</summary>
    public FrameRing Ring { get; } = new();

    /// <summary>The live meshes and the detail of their parts.</summary>
    public MeshStore Meshes { get; } = new();

    /// <summary>What is let go of once the frames that read it are done.</summary>
    public RetiredResources Retired { get; }

    /// <summary>The bindless textures and materials, which a shader that traces rays reads hits through.</summary>
    public ResourceTable Resources { get; }

    /// <summary>The acceleration structures rays are traced through, or null when the GPU can't trace.</summary>
    public RayTracing? Tracing { get; }

    /// <summary>Counts the changes that can change any light's shadow tile, such as a mesh or texture going.</summary>
    public ShadowWorld ShadowWorld { get; } = new();

    /// <summary>The samplers and set layouts every pass shares.</summary>
    public DescriptorKit Kit { get; }

    /// <summary>The GPU layer, which every stage and pass draws through.</summary>
    public GpuDevice Gpu { get; }

    /// <summary>Each frame in flight's command buffer, uniforms, instances and bones.</summary>
    public FrameSlots Frames { get; }

    /// <summary>What the frame being drawn leaves out, and the debug view it shows.</summary>
    public FrameSwitches Switches { get; } = new();

    /// <summary>The mesh behind a live handle. Tests read its buffers' addresses through it.</summary>
    public Mesh MeshFor(MeshHandle handle) => Meshes.LiveMesh(handle);

    /// <summary>
    /// The area, in a live mesh's own units, of the triangles in an index range, for <see cref="LightmapLayout.Build"/>.
    /// Read from a running total kept when the mesh was made. Throws for a mesh that isn't live.
    /// </summary>
    public float AreaOf(MeshHandle handle, uint firstIndex, uint indexCount) => Meshes.TriangleArea(handle, firstIndex, indexCount);

    /// <summary>How rays treat a material, for <see cref="TraceScene.Collect"/>.</summary>
    public TraceFlags TraceFlagsOf(MaterialHandle material) =>
        TraceEncoding.TraceFlagsFor(Resources.Materials[material].Cutouts, Resources.Materials[material].Flags);

    /// <summary>
    /// Frees the GPU layer, the bindless table, the meshes, the frame slots and the shared samplers, but not the
    /// device. The passes go first, so nothing drawn through the layer is left, and the table, the meshes and the frame
    /// slots before the layer, as their textures and buffers are the layer's. Skips what a constructor that failed
    /// partway didn't make.
    /// </summary>
    public void DisposeStores()
    {
        Resources?.Dispose();
        Meshes.Dispose();
        Frames?.Dispose();
        Kit?.Dispose();
        // A constructor that failed before it took the device from Vulkan's parts still frees Vulkan's layer.
        (Gpu ?? Vulkan?.Gpu)?.Dispose();
    }
}
