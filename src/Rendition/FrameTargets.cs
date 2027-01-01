using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;
using GpuSurface = Rendition.Gpu.GpuSurface;

namespace Rendition;

/// <summary>
/// The window's surface and the window's view, whose targets are at the render scale and made again when the window,
/// the render scale, the upscaler or a resolution changes, with FSR, which only the window's picture is drawn by.
/// </summary>
internal sealed class FrameTargets
{
    private readonly SceneStores _stores;
    private readonly SceneLighting _lights;
    private readonly FrameStages _stages;

    // What the frames' effects read of the targets.
    private readonly TargetUseHistory _uses = new();

    public FrameTargets(SceneStores stores, (SceneLighting Lights, FrameStages Stages) passes, (GpuSurface Window, GBuffer Scene) first)
    {
        _stores = stores;
        (_lights, _stages) = passes;
        Surface = first.Window;
        Main = new ViewState(stores, _lights, _stages.GpuTimer, first.Scene);
        Fsr = stores.Vulkan is null ? null : new FsrPass(stores.Vulkan, stores.Kit.FrameGroup, Main.Stages.PostStage.Meter.Layout);
        Pictures = new PictureCameras(stores, _lights, _stages);
    }

    /// <summary>The pictures cameras draw into besides the window. Their sizes are their own.</summary>
    public PictureCameras Pictures { get; }

    /// <summary>The window's surface: what the frame draws into and shows.</summary>
    public GpuSurface Surface { get; }

    /// <summary>The window's view: the scene's targets, the stages bound to them and the camera's history.</summary>
    public ViewState Main { get; }

    /// <summary>FSR, while it draws the window's picture, or null without Vulkan.</summary>
    public FsrPass? Fsr { get; }

    /// <summary>The FSR version in use, such as "3.1.4", or null while FSR isn't drawing the picture.</summary>
    public string? UpscalerVersion => Main.Upscaling ? Fsr!.Version : null;

    /// <summary>
    /// The window's surface, made while the backend started, and the first scene targets for it, without those that
    /// depend on the effects: the first frame's aren't known yet.
    /// </summary>
    public static (GpuSurface Window, GBuffer Scene) Start(SceneStores stores, GpuSurface surface) =>
        (surface, new GBuffer(stores.Gpu, SceneExtent(stores, surface.Extent), uses: TargetUses.None));

    /// <summary>
    /// Configures the surface, and makes the targets and the shadow maps again, when the window, the render scale, the
    /// upscaler or a resolution changed since the last frame, or an effect came on or went off that has targets of its
    /// own, so one that is off takes no memory. A frame with an empty scene frees no target for what it leaves out by
    /// itself.
    /// </summary>
    public void Keep(in FrameView view, RenderEffects viewOff)
    {
        var settings = _stores.Settings;
        _uses.Take(view, Main.GBuffer.Picture.Uses, viewOff, _stores.Switches.Needless);
        bool sharesLight = Main.GBuffer.Lighting.KeepsSharedLight(settings.LocalLightResolution, viewOff);
        bool upscalingChanged = KeepUpscaler(settings, viewOff);
        bool rebuilt = false;
        if (settings.SwapchainChanged || (uint)view.Width != Surface.Extent.Width || (uint)view.Height != Surface.Extent.Height)
        {
            rebuilt = Resize((uint)view.Width, (uint)view.Height);
        }

        // A surface configured at the same size keeps the targets, so the upscaler starting or stopping still asks for them.
        if ((!rebuilt && (upscalingChanged || TargetsChanged())) || sharesLight != Main.GBuffer.Lighting.SharesLight)
        {
            // Frames in flight still read the targets being replaced. Changing the scale, the upscaler or the
            // resolution of the reflections or the occlusion is rare.
            _stores.Gpu.Queue.WaitIdle();
            Rebuild(sharesLight);
        }

        if (_lights.KeepShadowMaps(viewOff))
        {
            WriteDescriptors();
        }
    }

    // Settles which upscaler draws this frame and returns whether that changed. FSR, and TAA below a render scale of 1,
    // draw the picture at the window's size, so starting or stopping either changes the targets.
    private bool KeepUpscaler(RenderSettings settings, RenderEffects viewOff)
    {
        if (Fsr is null && settings.UpscalerUsed == Upscaler.Fsr)
        {
            // Without Vulkan there is no FSR, so TAA draws, and the upscaler in use says so.
            settings.UpscalerUsed = Upscaler.Taa;
        }

        // Without anti-aliasing neither runs, and the scene is stretched to the window.
        bool antiAliasing = !viewOff.HasFlag(RenderEffects.AntiAliasing);
        bool upscaling = antiAliasing && Fsr is not null && settings.UpscalerUsed == Upscaler.Fsr && settings.RenderScale <= 1f;
        bool taaUpscaling = antiAliasing && settings.UpscalerUsed == Upscaler.Taa && settings.RenderScale < 1f;
        bool changed = upscaling != Main.Upscaling || taaUpscaling != Main.TaaUpscaling;
        Main.Upscaling = upscaling;
        Main.TaaUpscaling = taaUpscaling;
        return changed;
    }

    /// <summary>
    /// Configures the surface for the window's size, vsync and exclusive fullscreen. The scene's targets are only made
    /// again when the size changed, so switching vsync keeps the anti-aliasing history and the next picture is the
    /// same as it would have been. Returns whether the scene's targets were made again.
    /// </summary>
    public bool Resize(uint width, uint height)
    {
        var extent = Surface.Extent;
        Surface.Configure((int)width, (int)height, _stores.Settings.Vsync, _stores.Settings.ExclusiveFullscreen);
        _stores.Settings.SwapchainChanged = false;
        if (Surface.Extent.Width == extent.Width && Surface.Extent.Height == extent.Height)
        {
            return false;
        }

        Rebuild();
        return true;
    }

    /// <summary>Points the fullscreen passes at the current render targets.</summary>
    public void WriteDescriptors() => TargetDescriptors.Write(_stores, (_lights, _stages), this);

    /// <summary>Frees FSR, the pictures and the window's view's stages, before the stages every view shares.</summary>
    public void DisposeStages()
    {
        Fsr?.Dispose();
        Pictures.Dispose();
        Main.Stages.Dispose();
    }

    /// <summary>Frees the scene's targets and the surface.</summary>
    public void Dispose()
    {
        Main.GBuffer.Dispose();
        Surface.Dispose();
    }

    // Whether the scene's size, or the resolution of the reflections or the occlusion, is no longer the targets', or the
    // targets the frame reads aren't those that were made.
    private bool TargetsChanged()
    {
        var (settings, targets) = (_stores.Settings, Main.GBuffer);
        var scene = SceneExtent(_stores, Surface.Extent);
        return settings.ReflectionResolution != targets.Lighting.Reflections || settings.OcclusionResolution != targets.Occlusion.Resolution
            || scene.Width != targets.Extent.Width || scene.Height != targets.Extent.Height
            || _uses.Value != targets.Picture.Uses;
    }

    /// <summary>
    /// Replaces the scene's targets with ones at the window's size times the render scale, keeping the window's
    /// surface, with everything that follows their size: bloom's chain, the exposure meter's dispatch and the
    /// anti-aliasing history, which starts again.
    /// </summary>
    private void Rebuild(bool? sharesLight = null)
    {
        bool shares = sharesLight ?? Main.GBuffer.Lighting.SharesLight;
        var pictures = Main.GBuffer.Picture.Release();
        Main.GBuffer.Dispose();
        var settings = _stores.Settings;
        var scene = SceneExtent(_stores, Surface.Extent);
        // FSR keeps its own history, so the one here holds the lit scene, while TAA's holds its own picture.
        var display = Main.Upscaling || Main.TaaUpscaling ? Surface.Extent : scene;
        var targets = new GBuffer(
            _stores.Gpu, scene, display, settings.ReflectionResolution, settings.OcclusionResolution, Main.TaaUpscaling ? display : scene, _uses.Value,
            shares);
        if (Main.Upscaling)
        {
            try
            {
                Fsr!.SetTargets(scene, Surface.Extent, targets.Depth.Id, targets.Motion.Id);
            }
            catch (InvalidOperationException e) when (e is not GpuLostException)
            {
                // TAA draws instead, at the scene's size this frame and upscaling from the next, until the upscaler is
                // asked for again.
                Console.Error.WriteLine($"{e.Message} Anti-aliasing uses TAA instead.");
                settings.UpscalerUsed = Upscaler.Taa;
                Main.Upscaling = false;
                targets.Dispose();
                targets = new GBuffer(
                    _stores.Gpu, scene, reflections: settings.ReflectionResolution, occlusion: settings.OcclusionResolution, uses: _uses.Value,
                    sharesLight: shares);
            }
        }
        else
        {
            Fsr?.Release();
        }

        targets.Picture.Adopt(pictures);
        Main.Take(targets);
        _lights.FogStage.Resize(targets.Extent, (settings.VolumetricFogCellSize, settings.VolumetricFogSlices));
        WriteDescriptors();
    }

    /// <summary>The scene's size for a window this size, at the render scale.</summary>
    private static GpuExtent SceneExtent(SceneStores stores, GpuExtent window)
    {
        var (width, height) = SceneScale.Size((int)window.Width, (int)window.Height, stores.Settings.RenderScale, stores.MaxImageSize);
        return new GpuExtent((uint)width, (uint)height);
    }
}
