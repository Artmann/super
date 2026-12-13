using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// What one picture keeps from frame to frame: a view of its own, the texture its finished picture is copied into,
/// which is what materials and the overlay sample, and for each frame in flight its uniforms, its light clusters and
/// a frame group over them.
/// </summary>
internal sealed unsafe class PictureCameraState
{
    private readonly SceneStores _stores;
    private readonly CpuBuffer[] _uniforms = new CpuBuffer[FrameRing.Count];
    private readonly BufferId[] _clusters = new BufferId[FrameRing.Count];
    // Each slot's group, and the slot's count of groups made when it was.
    private readonly (BindGroupId Group, int Made)[] _groups = new (BindGroupId, int)[FrameRing.Count];

    /// <summary>
    /// Makes the picture's targets, as big as <paramref name="output"/>, and the stages bound to them. Waits for the GPU.
    /// </summary>
    public PictureCameraState(SceneStores stores, SceneLighting lights, GpuTimer timer, GpuTexture output)
    {
        _stores = stores;
        Output = output;
        var gpu = stores.Gpu;
        View = new ViewState(stores, lights, timer, new GBuffer(gpu, new GpuExtent((uint)output.Width, (uint)output.Height)));
        // A picture has no anti-aliasing, so bloom and tonemapping read the lit image.
        View.KeepDisplaySource(antiAliased: false);
        WriteSets(lights);
        for (int slot = 0; slot < FrameRing.Count; slot++)
        {
            _uniforms[slot] = CpuBuffer.Create(gpu, sizeof(FrameUniforms), BufferUsage.Uniform);
            _clusters[slot] = gpu.CreateBuffer(new BufferDescription(LocalLights.ClusterBytes, BufferUsage.Storage));
        }
    }

    /// <summary>The picture's targets, its stages and its exposure.</summary>
    public ViewState View { get; }

    /// <summary>The texture the finished picture is copied into each frame it is drawn. The texture table owns it.</summary>
    public GpuTexture Output { get; }

    /// <summary>What the picture's camera picked this frame.</summary>
    public PickedDraws Draws { get; } = new();

    /// <summary>This frame's camera, when one draws the picture.</summary>
    public PictureCamera Camera { get; set; }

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

    /// <summary>Points the picture's stages at its targets, the shadow maps and the clouds. While the GPU is idle.</summary>
    public void WriteSets(SceneLighting lights)
    {
        View.Stages.WriteSets(View.GBuffer, lights.ShadowPass.Target.Id, View.DisplaySource);
        View.Stages.PostStage.Flare.SetClouds(lights.CloudStage.Picture);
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

        View.Stages.Dispose();
        View.GBuffer.Dispose();
    }
}
