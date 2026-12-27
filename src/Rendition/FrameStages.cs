using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// The stages every view of a frame is drawn through: the opaque surfaces, what blends over the lit image, the grass,
/// the picture taken straight down, the game's compute and the finish into the window, with the trace debug view and
/// the GPU timer. The stages bound to one view's targets are in <see cref="ViewStages"/>.
/// </summary>
internal sealed class FrameStages
{
    public FrameStages(SceneStores stores, SceneLighting lights, GpuFormat windowFormat)
    {
        var (vulkan, kit, ring, meshes, resources) = (stores.Vulkan, stores.Kit, stores.Ring, stores.Meshes, stores.Resources);
        var map = lights.EnvironmentSky.Map;
        TraceScene = stores.Tracing is null ? null : new TraceScene(stores.TraceFlagsOf);
        TraceImagePass = stores.Tracing is null ? null
            : new TraceImagePass(vulkan!.Context, stores.Tracing, FrameRing.Count, (kit, lights.ProbeVolume), resources.Bindless!.Layout);
        UnlitDebugPass = new UnlitDebugPass(stores.Gpu, kit.FrameGroup, kit.LightingGroup);
        // Counting each pass's shaders needs a device feature; without it the frame is only timed.
        GpuWork = vulkan?.Context.Abilities.PipelineStatistics == true ? new GpuWorkCounter(stores.Gpu, FrameRing.Count, GpuTimer.FramePasses) : null;
        GpuTimer = new GpuTimer(stores.Gpu, FrameRing.Count, counter: GpuWork);
        FinishStage = new FinishStage(stores.Gpu, kit, ring, GpuTimer, (windowFormat, resources));
        BlendStage = new BlendStage(stores.Gpu, kit, (ring, GpuTimer, meshes), (resources, map, lights.ReflectionProbes), stores.Switches);
        OpaqueStage = new OpaqueStage(stores.Gpu, kit, ring, meshes, (resources, stores.Switches));
        Grass = new GrassStage(stores, GpuTimer);
        StorageBuffers = new RendererStorageBuffers(stores);
        Overhead = new OverheadStage(stores.Gpu, kit, OpaqueStage.Pass, (meshes.MeshSlots, meshes.DetailSlots));
        // The browser doesn't run a game's compute dispatches; every desktop backend does.
        GameCompute = stores.Gpu.Abilities.Info.Backend == GpuBackend.WebGpu ? null
            : new FrameComputeStage(stores, StorageBuffers, () => Overhead.Picture);
        // Compute writes the copies into the instance buffer, which the CPU writes too, and Direct3D 12 can't have both.
        Placed = vulkan is null ? null : new PlacedCopies(stores, StorageBuffers);
        Placings = new ParticlePlacings(stores, StorageBuffers);
        OpaqueStage.Pass.Grass = Grass;
    }

    /// <summary>What a frame's draws come to as the instances rays are traced through, or null when the GPU can't trace.</summary>
    public TraceScene? TraceScene { get; }

    /// <summary>Fills screen reflection misses or draws the ray debug view, or null when the GPU can't trace.</summary>
    public TraceImagePass? TraceImagePass { get; }

    /// <summary>Draws each surface's base colour in place of the lit picture, for the unlit and wireframe debug views.</summary>
    public UnlitDebugPass UnlitDebugPass { get; }

    /// <summary>Counts the shaders each pass runs, or null when the GPU can't count them.</summary>
    public GpuWorkCounter? GpuWork { get; }

    /// <summary>Times each pass while the GPU is measured.</summary>
    public GpuTimer GpuTimer { get; }

    /// <summary>The finish into the window, the overlay and screenshots.</summary>
    public FinishStage FinishStage { get; }

    /// <summary>Glass, particles and what else blends over the lit image.</summary>
    public BlendStage BlendStage { get; }

    /// <summary>The G-buffer and the decals.</summary>
    public OpaqueStage OpaqueStage { get; }

    /// <summary>The lit picture a frame takes straight down, for the game's compute dispatches.</summary>
    public OverheadStage Overhead { get; }

    /// <summary>The grass, grown over the ground before the shadows and the G-buffer draw it.</summary>
    public GrassStage Grass { get; }

    /// <summary>The game's compute dispatches, or null on a device that can't run them.</summary>
    public FrameComputeStage? GameCompute { get; }

    /// <summary>The parts drawn where the game's compute dispatches placed them, or null off Vulkan.</summary>
    public PlacedCopies? Placed { get; }

    /// <summary>The placed draws of a frame with the simulated particles drawn as models added.</summary>
    public ParticlePlacings Placings { get; }

    /// <summary>The game's storage buffers, which its compute dispatches bind.</summary>
    public RendererStorageBuffers StorageBuffers { get; }

    /// <summary>
    /// Frees the stages from the finish back to the G-buffer. The timer and the trace view go first, apart, and the
    /// views' own stages go with <see cref="FrameTargets.DisposeStages"/>.
    /// </summary>
    public void Dispose()
    {
        FinishStage.Dispose();
        UnlitDebugPass.Dispose();
        BlendStage.Dispose();
        Overhead.Dispose();
        OpaqueStage.Dispose();
        Grass.Dispose();
        GameCompute?.Dispose();
        Placed?.Dispose();
    }
}
