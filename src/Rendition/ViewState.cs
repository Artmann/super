using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// What one view keeps from frame to frame: its targets, the stages bound to them, and its camera's history. The
/// window's picture is one view. Nothing here knows about the window, so another camera's picture can have one too.
/// </summary>
internal sealed class ViewState
{
    private readonly SceneStores _stores;

    public ViewState(SceneStores stores, SceneLighting lights, GpuTimer timer, GBuffer targets)
    {
        _stores = stores;
        GBuffer = targets;
        Stages = new ViewStages(stores, lights, timer, targets);
        Cameras = new FrameCameras(this);
    }

    /// <summary>The view's targets.</summary>
    public GBuffer GBuffer { get; private set; }

    /// <summary>The stages bound to the view's targets.</summary>
    public ViewStages Stages { get; }

    /// <summary>The view's camera from frame to frame.</summary>
    public FrameCameras Cameras { get; }

    /// <summary>Whether FSR draws the view's picture now: only the window's, with anti-aliasing on and the scene no larger than it.</summary>
    public bool Upscaling { get; set; }

    /// <summary>
    /// Whether TAA draws the view's picture at the window's size from a smaller scene: only the window's, with
    /// anti-aliasing on, <see cref="Upscaler.Taa"/> in use and a render scale below 1.
    /// </summary>
    public bool TaaUpscaling { get; set; }

    /// <summary>
    /// Whether tonemapping and bloom are bound to the anti-aliased image or, with anti-aliasing left out, straight to
    /// the lit one.
    /// </summary>
    public bool ReadsAntiAliased { get; private set; } = true;

    /// <summary>What tonemapping and bloom read: the anti-aliased image, or the lit one when anti-aliasing is left out.</summary>
    public ViewId DisplaySource => ReadsAntiAliased ? GBuffer.Picture.Resolved.Id : GBuffer.Hdr.Id;

    /// <summary>
    /// Takes new targets, with what follows their size: bloom's chain, the exposure meter's dispatch and the
    /// anti-aliasing history, which starts again. The caller frees the old ones first, so the two never share the
    /// GPU's memory, and writes the sets afterwards.
    /// </summary>
    public void Take(GBuffer targets)
    {
        GBuffer = targets;
        Stages.PostStage.Resize(DisplaySource, GBuffer);
    }

    /// <summary>Takes what the view's lens, grade, flare, paint and fog scattering do this frame, leaving <paramref name="off"/> out.</summary>
    public void TakePost(in FrameView view, RenderEffects off)
    {
        var (post, ring) = (Stages.PostStage, _stores.Ring.Index);
        post.TakeLens(view, off, GBuffer.Extent, (_stores.Resources.Textures, ring));
        post.Grade.Take(PostGrade.Without(view.Picture.Post, off), ring);
        var fog = Fog.Pack(view.Weather.Fog, off, underwater: _stores.Switches.Underwater(view) && !off.HasFlag(RenderEffects.Underwater));
        float volumetric = VolumetricFog.Pack(view.Weather.Fog, view.Extras.FogVolumes.Length, off, underwaterReach: null).X;
        // Under water the fog is the water's, and a debug view of plain colours has none.
        bool scatters = !_stores.Switches.Underwater(view) && !PlainViews.Shown(_stores.Switches);
        Stages.FogScatter.Take(scatters ? FogScatterConstants.For(view.Weather.Fog, fog.X, volumetric) : null);
        post.Flare.Take(view, off, fog, (ring, GBuffer.Picture.HistoryReady, GBuffer.Extent));
        post.Paint.Take(view, off, (int)GBuffer.Picture.Display.Height);
    }

    /// <summary>Points bloom, tonemapping, the meter and depth of field at the anti-aliased image or the lit one.</summary>
    public void KeepDisplaySource(bool antiAliased)
    {
        if (antiAliased == ReadsAntiAliased)
        {
            return;
        }

        // Frames in flight still read the sets being rewritten. Changing this is rare.
        _stores.Gpu.Queue.WaitIdle();
        ReadsAntiAliased = antiAliased;
        Stages.PostStage.SetSource(DisplaySource, GBuffer);
    }
}
