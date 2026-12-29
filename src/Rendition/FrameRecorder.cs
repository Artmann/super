using Rendition.Gpu.Vulkan;
using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// Records a frame's command list: the uploads, the chunk bakes going up and a slice of the background bake, the
/// sky, and then the frame itself, from the shadow maps to the window.
/// </summary>
internal sealed unsafe class FrameRecorder(
    FrameParts parts, RendererBaking baking, FrameDrawPicker picker, RendererStats stats)
{
    /// <summary>
    /// Records the frame's command list: the uploads, a bake slice, the sky, and then the frame itself. Counts its
    /// draw calls while the GPU is measured.
    /// </summary>
    public void Record(in FrameSlot frame, (ViewState View, ViewId Image) into, in FrameView view, in FrameDraws draws, bool timed)
    {
        var (stores, stages) = (parts.SceneStores, parts.FrameStages);
        stages.GameCompute?.Prepare(view.Extras.ShaderInputs);
        long issued = DrawCallCount.Issued;
        var list = Begin();
        // One top-level structure a frame, shared by reflections, the trace debug view and probe updates, made only on
        // a frame that traces something.
        TopLevelStructure? traced = null;
        if (stores.Switches.TraceView || parts.SceneLighting.LightProbes.TracesBatch || TraceReflections(into.View.GBuffer))
        {
            // After the uploads, so a mesh made this frame is traced this frame. From here until the submit below,
            // nothing may destroy or change a material: see RayTracing.TopLevel.
            traced = stores.Tracing!.TopLevel(stores.Vulkan!.Gpu.Native(list), stages.TraceScene!.Collect(draws.Scene));
        }

        int overlayQuads = stages.FinishStage.UploadOverlay(view.Extras.Overlay);
        stages.FinishStage.UploadMarks(view, into.View.Stages.Hidden.Lines);
        stages.BlendStage.Upload(view);

        stages.OpaqueStage.UploadDecals();
        // Before anything draws surfaces, so the overhead capture and the camera use the same pipelines.
        stages.OpaqueStage.Pass.Use(SurfaceCuts.Kept(stores.Switches.Off, namesBakes: baking.Frame.Last is not null), lines: stores.Switches.Unlit == UnlitView.Lines);
        stages.Grass.Upload();
        if (timed)
        {
            stages.GpuTimer.Begin(list, stores.Ring.Index);
        }

        RecordBeforePasses(list, frame.Group, view.Extras.ShaderInputs);

        // Worked out here, just before the frame is recorded, so a frame that is never drawn doesn't move the clock.
        into.View.Stages.PostStage.StepExposure(view, stores.Switches.Off);
        parts.FrameTargets.Pictures.Ready(view);
        RecordFrame(list, frame.Group, into, new FrameDraws(draws.Camera, draws.Scene, traced), (view.Picture, overlayQuads));
        stages.GpuTimer.End(list);
        stats.DrawCalls = stores.Settings.MeasureGpu ? (int)(DrawCallCount.Issued - issued) : 0;
    }

    // What the frame's passes read, each measured by the timer as a pass of its own: the sky, then the grass.
    private void RecordBeforePasses(CommandList list, BindGroupId frameSet, in FrameShaderInputs compute)
    {
        var stages = parts.FrameStages;

        stages.GameCompute?.Record(list, compute);
        if (stages.GameCompute is not null && compute.Data is { } data)
        {
            // After the dispatches, so the surface shaders read what this frame's compute wrote.
            list.Copy(stages.StorageBuffers.BufferOf(data), 0, parts.SceneStores.Frames.ShaderData, 0, stages.StorageBuffers.SizeOf(data));
        }

        stages.Placed?.Record(list, parts.SceneStores.Frames[parts.SceneStores.Ring.Index].Instances);
        stages.GpuTimer.Mark(list);

        // A changed sky, redrawn before the frame's passes read it. It waits on the GPU for earlier reads itself, so the
        // bake slice recorded before it traces last frame's sky, a frame behind, which the timer leaves out of the
        // "Sky" pass.
        parts.SceneLighting.EnvironmentSky.RecordFrame(list);
        stages.GpuTimer.Mark(list);

        // The grass's blades, scattered before the shadows and the G-buffer draw them.
        stages.Grass.Record(list, frameSet);
        stages.GpuTimer.Mark(list);
    }

    /// <summary>
    /// Begins the frame's command list, after the writes waiting, with this frame's share of the chunk bakes going up and a
    /// slice of the background bake. The layer ends and submits them; see <see cref="FramePresenter.Submit"/>.
    /// </summary>
    private CommandList Begin()
    {
        var stores = parts.SceneStores;
        var retiring = stores.Retired.AfterRecording;
        var list = stores.Gpu.Queue.BeginFrame(stores.Ring.Index, retiring.FreedOthers);
        // The chunk bakes no copy named this frame are let go once it is done.
        baking.ChunkBakes.EndFrame(retiring.FreedTextures, retiring.FreedOthers);
        // After the uploads, so a mesh made this frame is in the bake's scene.
        baking.Background?.Slicer.RecordSlice(list);
        return list;
    }

    private void RecordFrame(CommandList list, BindGroupId frameSet, (ViewState View, ViewId Image) into, in FrameDraws draws,
        in (PictureSettings Picture, int OverlayQuads) finish)
    {
        var (stages, targets, view) = (parts.FrameStages, parts.FrameTargets, into.View);
        var (gBuffer, own) = (view.GBuffer, view.Stages);

        // Ldr still holds the last frame, so it's kept before this frame draws over it.
        own.HeldPicture.Record(list, gBuffer);
        RecordScene(list, frameSet, view, draws);
        // Before anti-aliasing, whose history smooths it, and while the depth still lines up with the picture.
        own.FogScatter.Record(list, frameSet);
        stages.GpuTimer.Mark(list);
        var display = (view.ReadsAntiAliased, parts.SceneStores.Switches.Off);
        own.ResolveStage.Record(list, frameSet, gBuffer, view.Upscaling ? (targets.Fsr!, view.Cameras.FsrFrame, own.PostStage.Meter.Group) : null, display);
        stages.GpuTimer.Mark(list);

        // Readied before the tonemap, which fills the window's image itself when the finish would only copy it there.
        var window = (targets.Surface, into.Image);
        var transition = own.HeldPicture.Transition;
        var fill = FinishStage.WindowToFill(window, gBuffer, finish.Picture, display.Off, transition);
        targets.Surface.Begin(list);
        own.PostStage.Record(list, frameSet, gBuffer, display, fill);
        stages.FinishStage.Record(list, frameSet, window, (gBuffer, transition, Filled: fill is not null), finish.OverlayQuads);
    }

    /// <summary>
    /// Draws and lights the frame's scene into the HDR target. Its shadow draws were picked per cascade by
    /// <see cref="FrameDrawPicker.Select"/>. The whole scene's draws update this frame's batch of light probes and its
    /// reflection probe capture.
    /// </summary>
    private void RecordScene(CommandList list, BindGroupId frameSet, ViewState view, in FrameDraws draws)
    {
        var (stores, lights, stages) = (parts.SceneStores, parts.SceneLighting, parts.FrameStages);
        var (gBuffer, own) = (view.GBuffer, view.Stages);
        var instances = stores.Frames[stores.Ring.Index].Instances;

        lights.SunShadows.Record(list, frameSet, instances, stages.Placed);
        lights.LocalLightShadows.RecordTiles(list, frameSet, instances);
        stages.GpuTimer.Mark(list);
        lights.SunShadows.Finish(list, frameSet, stages.Grass);
        stages.GpuTimer.Mark(list);
        RecordLightSetup(list, frameSet, draws, instances);

        // The picture cameras' pictures, before the window's, whose surfaces show them. Timed as one pass.
        RecordPictures(list, view);
        stages.GpuTimer.Mark(list);
        stages.OpaqueStage.Record(list, gBuffer, frameSet, draws.Camera,
            new OpaqueInputs(instances, baking.Frame, lights.EnvironmentSky.Sh, view.Cameras.Motion, picker.CameraChunks, picker.DepthFirstView)
            {
                Placed = stages.Placed?.Camera ?? default,
            });

        // Before anything see-through is drawn, which hides nothing. Too small to time on its own.
        own.OccluderCapture.Record(list);

        // The opaque stage marked the G-buffer's draws and the grass's blades, so this ends the decals.
        stages.GpuTimer.Mark(list);

        own.OcclusionStage.Record(list, gBuffer, frameSet, stores.Switches.Off, stages.GpuTimer);
        RecordShown(list, frameSet, view, draws);
    }

    private bool TraceReflections(GBuffer buffer) =>
        parts.SceneStores.Settings.RayReflections && parts.SceneStores.Tracing is not null
        && parts.SceneStores.Switches.Unlit == UnlitView.Off && buffer.Picture.HistoryReady
        && (parts.SceneStores.Switches.Off & (RenderEffects.Reflections | RenderEffects.Specular)) == 0;

    /// <summary>What turns the G-buffer into the picture: the lit scene and what blends over it, or a debug view in their place.</summary>
    private void RecordShown(CommandList list, BindGroupId frameSet, ViewState view, in FrameDraws draws)
    {
        var (stores, lights, stages) = (parts.SceneStores, parts.SceneLighting, parts.FrameStages);
        var (gBuffer, own) = (view.GBuffer, view.Stages);
        if (stores.Switches.TraceView && draws.Traced is { } scene)
        {
            RecordTraceView(list, gBuffer, frameSet, scene);
            return;
        }

        if (stores.Switches.Unlit != UnlitView.Off)
        {
            RecordUnlitView(list, gBuffer, frameSet, own.LightingStage.LightingGroup);
            return;
        }

        var instances = stores.Frames[stores.Ring.Index].Instances;
        own.LightingStage.RecordReflections(list, gBuffer, frameSet, stores.Switches.Off);
        if (draws.Traced is { } geometry && TraceReflections(gBuffer))
        {
            TraceImage(list, frameSet, geometry, (gBuffer, true));
        }

        stages.GpuTimer.Mark(list);
        own.LightingStage.RecordLighting(list, gBuffer, frameSet, (stores.Switches.Off & ~stores.Switches.Needless, lights.LocalLightShadows.InView), stages.GpuTimer);
        stages.BlendStage.Record(list, gBuffer, frameSet, draws.Camera, (instances, lights.LightProbes, own.LightingStage.LightingGroup));
    }

    /// <summary>
    /// Draws the picture cameras' pictures, a split's second camera's included, which the window's held picture then takes
    /// for the finish pass to show beside the window's own.
    /// </summary>
    private void RecordPictures(CommandList list, ViewState view)
    {
        var pictures = parts.FrameTargets.Pictures;
        pictures.Record(list, baking.Frame, view.Cameras.Motion);
        if (pictures.SplitHeld is not null)
        {
            view.Stages.HeldPicture.TakeSecond(view.GBuffer);
        }
    }

    /// <summary>
    /// Updates the light probes, the reflection probe capture and the planar reflection, sorts the lights into clusters
    /// and fills the volumetric fog, each as a timed pass, ahead of the G-buffer.
    /// </summary>
    private void RecordLightSetup(CommandList list, BindGroupId frameSet, in FrameDraws draws, InstanceBuffer instances)
    {
        var (lights, timer) = (parts.SceneLighting, parts.FrameStages.GpuTimer);

        // After the lights' tiles, which the probes' captures read for point and spot light shadows.
        lights.LightProbes.Record(list, frameSet, draws.Scene, instances, draws.Traced);
        timer.Mark(list);

        // After the light probes, whose light the capture's surfaces take.
        lights.FrameReflectionCapture.Record(list, frameSet, draws.Scene, instances);
        timer.Mark(list);

        // After the sun's cascades and the light probes, which light the mirror's surfaces.
        lights.Planar.Record(list, frameSet, instances);

        // After the sun's cascades and the lights' tiles, which shadow the capture from above. Timed with the mirror.
        var stores = parts.SceneStores;
        parts.FrameStages.Overhead.Record(list, stores.Frames[stores.Ring.Index].OverheadGroup, instances);
        timer.Mark(list);

        if (lights.LocalLightShadows.ClustersNeeded)
        {
            lights.LocalLightShadows.RecordClusters(list, frameSet);
        }

        timer.Mark(list);

        // The clouds need the sky's tables, and the fog and the lighting pass their shadow map and picture.
        lights.CloudStage.Record(list, frameSet);
        timer.Mark(list);

        // The fog's air needs the shadow maps and the light lists, and the lighting pass needs the fog.
        lights.FogStage.Record(list, frameSet);

        timer.Mark(list);
    }

    private void TraceImage(CommandList list, BindGroupId frameSet, TopLevelStructure scene, (GBuffer Buffer, bool Reflections) target)
    {
        var stores = parts.SceneStores;
        var vulkan = stores.Vulkan!.Gpu;
        parts.FrameStages.TraceImagePass!.Record(vulkan.Native(list), stores.Ring.Index, scene,
            (vulkan.Bridge.HandleOf(frameSet), stores.Resources.Bindless!.Set), target);
    }

    /// <summary>
    /// The trace debug view writes Hdr in place of lighting, and nothing blends over it. Marks the timer as the passes it stands in for would.
    /// </summary>
    private void RecordTraceView(CommandList list, GBuffer targets, BindGroupId frameSet, TopLevelStructure scene)
    {
        var timer = parts.FrameStages.GpuTimer;
        timer.Mark(list);
        TraceImage(list, frameSet, scene, (targets, false));
        timer.Mark(list);
        timer.Mark(list);
        timer.Mark(list);
    }

    /// <summary>
    /// The unlit and wireframe debug views write Hdr from the G-buffer's base colour in place of lighting, and nothing
    /// blends over it. The simulated particles still step, though none is drawn, so they have carried on when the lit
    /// scene comes back. Marks the timer as the passes it stands in for would.
    /// </summary>
    private void RecordUnlitView(CommandList list, GBuffer targets, BindGroupId frameSet, BindGroupId lightingGroup)
    {
        var timer = parts.FrameStages.GpuTimer;
        timer.Mark(list);
        parts.FrameStages.BlendStage.RecordPools(list);
        parts.FrameStages.UnlitDebugPass.Record(list, targets, frameSet, lightingGroup);
        timer.Mark(list);
        timer.Mark(list);
        timer.Mark(list);
    }
}
