using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// Draws a frame from start to end: keeps the targets, takes the effects and the bakes, plans the probes, writes the
/// uniforms, picks the draws, records, submits and presents. <see cref="Render"/> allocates nothing on the managed
/// heap unless the window has been resized.
/// </summary>
internal sealed class FrameDrawer
{
    private readonly FrameParts _parts;
    private readonly RendererBaking _baking;
    private readonly FrameDrawPicker _picker;
    private readonly FrameRecorder _recorder;
    private readonly FramePresenter _presenter;
    private readonly StudioSplit _studio = new();

    // The view's lights with the sun coloured by the physical sky's air; see SkyModel.Tinted.
    private DirectionalLight[] _tintedLights = [];
    private bool _drawingWithoutBakedLights;

    // While Capture draws its frame.
    private bool _capturing;

    public FrameDrawer(FrameParts parts, RendererBaking baking, RendererStats stats)
    {
        _parts = parts;
        _baking = baking;
        _picker = new FrameDrawPicker(parts, baking.Frame, stats);
        FrameUniformWriter = new FrameUniformWriter(parts, baking.Frame);
        _recorder = new FrameRecorder(parts, baking, _picker, stats);
        _presenter = new FramePresenter(parts, baking.Background, stats);
    }

    /// <summary>Writes each frame's uniforms, and keeps what the last frame's gave, for tests.</summary>
    public FrameUniformWriter FrameUniformWriter { get; }

    /// <summary>What tests do to the live light probes, made when first asked for. Needs Vulkan.</summary>
    public ProbeTestHooks ProbeTests => field ??= MakeProbeTests();

    private ProbeTestHooks MakeProbeTests()
    {
        var stores = _parts.SceneStores;
        var vulkan = stores.Vulkan ?? throw new InvalidOperationException("The probe test hooks need Vulkan.");
        return new ProbeTestHooks(vulkan.Context, _parts.SceneLighting.LightProbes, stores.Kit,
            () => vulkan.Gpu.Bridge.HandleOf(stores.Frames[FrameUniformWriter.LastSlot].Group), _parts.FrameTargets.WriteDescriptors);
    }

    /// <summary>
    /// Draws the frame, with the sun coloured by the physical sky's air. Draws only for pictures are left out of
    /// everything but the picture cameras.
    /// </summary>
    public void Render(in FrameView view, ReadOnlySpan<DrawItem> draws)
    {
        var all = _studio.Split(draws, out int sceneCount);
        RenderTinted(SkyModel.Tinted(view, ref _tintedLights), new FrameDrawList(all, sceneCount));
    }

    /// <summary>Asks for the next frame drawn to be read back. See <see cref="Renderer.RequestCapture"/>.</summary>
    public FrameCapture RequestCapture() => _parts.FrameTargets.Surface.RequestCapture();

    /// <summary>Draws the frame at the view's size and reads its picture back as RGBA bytes, waiting for the GPU.</summary>
    public byte[] Capture(in FrameView view, ReadOnlySpan<DrawItem> draws, out int width, out int height)
    {
        var (gpu, targets) = (_parts.SceneStores.Gpu, _parts.FrameTargets);
        var surface = targets.Surface;
        if (view.Width != surface.Width || view.Height != surface.Height)
        {
            targets.Resize((uint)view.Width, (uint)view.Height);
        }

        // A capture the game asked for is shared: this frame completes it too, and a frame that isn't drawn leaves it.
        bool ours = surface.Requested is null;
        var capture = surface.RequestCapture();
        try
        {
            _capturing = true;
            Render(view, draws);
        }
        finally
        {
            _capturing = false;
            // A frame that throws, such as for a draw it can't make, must not leave the next frame copying it.
            if (ours)
            {
                surface.Cancel(capture);
            }
        }

        if (capture.Frame < 0)
        {
            throw new InvalidOperationException("The window changed while capturing, so no frame was rendered.");
        }

        gpu.Queue.WaitIdle();
        surface.Collect(capture.Frame);
        (width, height) = (capture.Width, capture.Height);
        return capture.Pixels;
    }

    private void RenderTinted(in FrameView view, FrameDrawList list)
    {
        var draws = list.Scene;
        if (view.Width <= 0 || view.Height <= 0)
        {
            return; // Minimized: there is nothing to present to.
        }

        var (stores, targets) = (_parts.SceneStores, _parts.FrameTargets);
        var viewOff = stores.Switches.TakeDebugView(view, stores.Tracing is not null, stores.Gpu.Abilities.NoTraceReason);
        targets.Keep(view, viewOff);
        TakeEffects(view, viewOff);
        bool antiAliased = !stores.Switches.Off.HasFlag(RenderEffects.AntiAliasing);
        targets.Main.KeepDisplaySource(antiAliased);

        CheckDraws(view, draws);
        if (!_drawingWithoutBakedLights && DrewWithoutBakedLights(view, list))
        {
            return;
        }

        if (_parts.SceneLighting.KeepProbeStorage())
        {
            targets.WriteDescriptors();
        }

        ref FrameSlot frame = ref stores.Frames[stores.Ring.Index];
        if (!_presenter.Acquire(view, out var image))
        {
            return;
        }

        bool timed = _presenter.Reset();
        int cameraCount = WriteFrameData(ref frame, targets.Main, view, list);
        _recorder.Record(frame, (targets.Main, image), view, new FrameDraws(_picker.CameraDraws(cameraCount), draws), timed);
        _presenter.Submit();
        _presenter.Present(view);
        stores.Ring.MoveToNextSlot();
    }

    /// <summary>
    /// Takes the effects the frame leaves out, and what follows from them: the wind's reach, the fade rules, the
    /// volumetric fog's, the clouds' and the mirror's targets, depth of field and the grade's table.
    /// </summary>
    private void TakeEffects(in FrameView view, RenderEffects viewOff)
    {
        var (stores, targets) = (_parts.SceneStores, _parts.FrameTargets);
        var settings = stores.Settings;
        var scene = targets.Main.GBuffer.Extent;
        stores.Switches.Take(view, viewOff, stores.Resources.Materials, settings.SmallestPixels, (int)scene.Height);
        if (_parts.SceneLighting.FogStage.KeepTargets(view, scene, (settings.VolumetricFogCellSize, settings.VolumetricFogSlices)))
        {
            targets.WriteDescriptors();
        }

        if (_parts.SceneLighting.CloudStage.KeepTargets(view, scene))
        {
            targets.WriteDescriptors();
        }

        if (_parts.SceneLighting.Planar.KeepTargets(view, scene))
        {
            targets.WriteDescriptors();
        }

        // Grows its own targets, which nothing else reads but the game's compute passes, bound as the frame is recorded.
        _parts.FrameStages.Overhead.Plan(view);
        targets.Main.TakePost(view, stores.Switches.Off);
        targets.Pictures.Plan(view, targets.Main);
    }

    /// <summary>
    /// Checks the decals, the static draws, the placed draws and the baked chunks before anything is recorded, so a frame that can't be
    /// drawn throws with the frame untouched.
    /// </summary>
    private void CheckDraws(in FrameView view, ReadOnlySpan<DrawItem> draws)
    {
        _parts.FrameStages.OpaqueStage.PrepareDecals(view);
        _parts.FrameStages.FinishStage.PrepareGridOverlays(view);
        _parts.FrameStages.Grass.Prepare(view, _parts.SceneStores.Switches.Off, _parts.SceneStores.Settings.GrassDetail);
        BakeIds.CheckStaticDraws(draws);
        _parts.FrameStages.Placed?.Check(view.Extras.ShaderInputs.Placed);
        if (view.Extras.ShaderInputs.Data is { } data && _parts.FrameStages.StorageBuffers.SizeOf(data) > FrameShaderInputs.MaxDataBytes)
        {
            throw new ArgumentException(
                $"The surface shaders' data can be at most {FrameShaderInputs.MaxDataBytes} bytes, not {_parts.FrameStages.StorageBuffers.SizeOf(data)}.");
        }
        BakeFiles.CheckChunks(view.Baked.Chunks);
    }

    /// <summary>
    /// Takes the finished bakes, works out the frame's baked areas and moves the background bake on. True when a fresh
    /// bake has taken some lights over, and the frame has been drawn again without them, its sun tinted already.
    /// </summary>
    private bool DrewWithoutBakedLights(in FrameView view, FrameDrawList list)
    {
        var draws = list.Scene;
        // Before the bakes are resolved, so a file Done saves can be fresh this very frame.
        _baking.Background?.TakeFinished();

        // Worked out once, from the original view: a frame drawn again without its baked sun keeps the sky that sun
        // lights, and its disc.
        _parts.SceneLighting.EnvironmentSky.Follow(view, _parts.SceneStores.Switches.Off);
        bool relit = _baking.Frame.TryResolve(view, draws, _baking.Bakes, out var withoutBakedLights);

        // From the frame with every light, since a bake takes the lights a fresh bake would drop.
        _baking.Background?.Update(view, draws, _baking.LastFrame);
        if (!relit)
        {
            return false;
        }

        _drawingWithoutBakedLights = true;
        try
        {
            RenderTinted(withoutBakedLights, list);
        }
        finally
        {
            _drawingWithoutBakedLights = false;
        }

        return true;
    }

    /// <summary>
    /// Works out the camera, plans the probes, writes the frame's uniforms, bones and chunks, and picks what each view draws. Returns how
    /// many draws the camera has, at the head of <see cref="FrameDrawPicker.CameraDraws"/>.
    /// </summary>
    private int WriteFrameData(ref FrameSlot frame, ViewState target, in FrameView view, FrameDrawList list)
    {
        var draws = list.Scene;
        var (stores, lights) = (_parts.SceneStores, _parts.SceneLighting);
        var camera = target.Cameras.Of(view, !stores.Switches.Off.HasFlag(RenderEffects.AntiAliasing));
        _parts.FrameStages.FinishStage.SetDepthShift(camera.Shift);
        // Before the uniforms, which carry the probes' sun shadow maps and whether surfaces read the probes.
        int frameNumber = target.Cameras.FrameNumber;
        int probeInstances = lights.PlanProbes(view, draws, frameNumber) + lights.FrameReflectionCapture.Plan(view, draws, frameNumber);
        lights.Planar.Plan(view);

        bool castsShadow = FrameUniformWriter.Write(frame, target, view, camera, _picker.Casters(list.All));
        int mirrorCount = lights.Planar.Select(_picker, view, draws);
        var overhead = _parts.FrameStages.Overhead;
        int overheadCount = overhead.Select(_picker, draws);
        int pictureCount = _parts.FrameTargets.Pictures.Select(_picker, list);
        FrameSlots.WriteBones(frame, view.Bones);
        target.Cameras.Advance(frame, view, draws, camera);
        target.Stages.HeldPicture.Take(view.Picture.Transition, _parts.FrameTargets.Pictures.SplitHeld is null ? null : view.Picture.Split);
        var (cameraCount, shadowCount) = _picker.Select(
            view, (camera.ViewProjection, (int)target.GBuffer.Extent.Height, Hiding(target, view, camera)), draws, castsShadow);
        int tileDrawCount = _picker.SelectTiles(draws, view.Extras.ShaderInputs.Still);
        var placed = _parts.FrameStages.Placed;
        var placedDraws = placed is null ? [] : _parts.FrameStages.Placings.With(view.Extras.ShaderInputs.Placed, _parts.FrameStages.BlendStage.Pools);
        int placedCount = placed?.Plan(placedDraws, _picker.CameraView, lights.SunShadows.Views) ?? 0;
        stores.Frames.ResetInstances(
            ref frame, cameraCount + shadowCount + tileDrawCount + probeInstances + mirrorCount + overheadCount + pictureCount + placedCount, placedCount);
        _baking.Frame.Relight.WriteTo(frame.Chunks, _baking.Frame.MaskSlots.SpaceSlots);
        // Last, as a copy of the frame's uniforms once they are whole.
        overhead.WriteUniforms(frame);
        _parts.FrameTargets.Pictures.WriteUniforms(frame, view);
        return cameraCount;
    }

    /// <summary>
    /// What hides things from the window's camera this frame, or null when nothing is to be left out for being hidden:
    /// with <see cref="RenderEffects.OcclusionCulling"/> or all culling off, and in a picture read back while waiting,
    /// which must owe nothing to the frames before it. A cut forgets what the last shot saw.
    /// </summary>
    private Occluders? Hiding(ViewState target, in FrameView view, in FrameCamera camera)
    {
        var (capture, switches) = (target.Stages.OccluderCapture, _parts.SceneStores.Switches);
        bool hides = switches.Culls && !switches.Off.HasFlag(RenderEffects.OcclusionCulling) && !_capturing;
        if (!hides || view.Picture.Transition.Cut)
        {
            capture.Forget();
        }

        return hides ? capture.Aim(new OccluderCamera(camera.ViewProjection, view.CameraPosition)) : null;
    }
}
