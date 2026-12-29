using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// What one picture keeps from frame to frame: a view of its own, the texture its finished picture is copied into,
/// which is what materials and the overlay sample, what its finish reads, and for each frame in flight its uniforms,
/// its light clusters and a frame group over them.
/// </summary>
internal sealed unsafe class PictureCameraState
{
    private readonly SceneStores _stores;
    private readonly CpuBuffer[] _uniforms = new CpuBuffer[FrameRing.Count];
    private readonly BufferId[] _clusters = new BufferId[FrameRing.Count];
    // Each slot's group, and the slot's count of groups made when it was.
    private readonly (BindGroupId Group, int Made)[] _groups = new (BindGroupId, int)[FrameRing.Count];
    private readonly ImageGroup _finishSources;

    /// <summary>
    /// Makes the picture's targets, as big as <paramref name="output"/>, or <paramref name="size"/> when it has none, and
    /// the stages bound to them. Waits for the GPU.
    /// </summary>
    public PictureCameraState(
        SceneStores stores, SceneLighting lights, (FrameStages Stages, FinishPass Finish) passes, GpuExtent size, GpuTexture? output)
    {
        _stores = stores;
        Output = output;
        var gpu = stores.Gpu;
        View = new ViewState(stores, lights, passes.Stages.GpuTimer, new GBuffer(gpu, size));
        Layers = new PictureLayers(stores, passes.Stages);
        WriteSets(lights);
        _finishSources = passes.Finish.SourcesFor(View.GBuffer.Picture.Ldr.Id);
        for (int slot = 0; slot < FrameRing.Count; slot++)
        {
            _uniforms[slot] = CpuBuffer.Create(gpu, sizeof(FrameUniforms), BufferUsage.Uniform);
            _clusters[slot] = gpu.CreateBuffer(new BufferDescription(LocalLights.ClusterBytes, BufferUsage.Storage));
        }
    }

    /// <summary>The picture's targets, its stages and its camera's history.</summary>
    public ViewState View { get; }

    /// <summary>What the picture's decals, glass and particles keep.</summary>
    public PictureLayers Layers { get; }

    /// <summary>
    /// The texture the finished picture is copied into each frame it is drawn, which the texture table owns, or none for
    /// the second camera of a split, whose picture the finish pass reads from the window's held picture.
    /// </summary>
    public GpuTexture? Output { get; }

    /// <summary>What the picture's camera picked this frame.</summary>
    public PickedDraws Draws { get; } = new();

    /// <summary>This frame's camera, when one draws the picture.</summary>
    public PictureCamera Camera { get; set; }

    /// <summary>What the picture leaves out this frame: the frame's switches, what a picture never draws and its camera's.</summary>
    public RenderEffects Off { get; set; }

    /// <summary>The picture's grade, retro pixels and paint this frame.</summary>
    public PictureSettings Settings { get; set; }

    /// <summary>This frame's camera with its shift and last frame's, once the uniforms are written.</summary>
    public FrameCamera Shot { get; set; }

    /// <summary>The count of recorded frames when the picture was last drawn, to tell whether it was last frame.</summary>
    public long LastDrawn { get; set; } = -1;

    /// <summary>What the finish reads: the picture's tonemapped image.</summary>
    public BindGroupId FinishSources => _finishSources.Id;

    /// <summary>The picture's uniforms for a frame slot.</summary>
    public CpuBuffer Uniforms(int slot) => _uniforms[slot];

    /// <summary>
    /// The frame group over the picture's uniforms and clusters for the slot of <paramref name="frame"/>, made again
    /// when the slot's own groups have been. Only for the frame being recorded, whose slot nothing in flight reads.
    /// </summary>
    public BindGroupId Group(in FrameSlot frame)
    {
        int slot = _stores.Ring.Index;
        ref var kept = ref _groups[slot];
        if (kept.Group.Value == 0 || kept.Made != frame.GroupsMade)
        {
            if (kept.Group.Value != 0)
            {
                _stores.Gpu.Destroy(kept.Group);
            }

            kept = (_stores.Frames.MakeGroup(frame, _uniforms[slot].Id, _clusters[slot]), frame.GroupsMade);
        }

        return kept.Group;
    }

    /// <summary>
    /// Points the picture's stages, glass, particles and decals at its targets, the shadow maps, the probes and the
    /// clouds. While the GPU is idle.
    /// </summary>
    public void WriteSets(SceneLighting lights)
    {
        View.Stages.WriteSets(View.GBuffer, lights.ShadowPass.Target.Id, View.DisplaySource);
        View.Stages.PostStage.Flare.SetClouds(lights.CloudStage.Picture);
        Layers.WriteSets(View.GBuffer, lights);
    }

    /// <summary>Frees everything but <see cref="Output"/>. While the GPU is idle.</summary>
    public void Dispose()
    {
        var gpu = _stores.Gpu;
        for (int slot = 0; slot < FrameRing.Count; slot++)
        {
            if (_groups[slot].Group.Value != 0)
            {
                gpu.Destroy(_groups[slot].Group);
            }

            _uniforms[slot].Dispose();
            gpu.Destroy(_clusters[slot]);
        }

        _finishSources.Dispose();
        Layers.Dispose();
        View.Stages.Dispose();
        View.GBuffer.Dispose();
    }
}
