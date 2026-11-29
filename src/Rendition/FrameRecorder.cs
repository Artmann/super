using Silk.NET.Vulkan;
using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;
using static Rendition.PassStages;

namespace Rendition;

/// <summary>
/// Records a frame's command list: the uploads, the chunk bakes going up and a slice of the background bake, the
/// sky, and then the frame itself, from the shadow maps to the window.
/// </summary>
internal sealed unsafe class FrameRecorder(
    FrameParts parts, RendererBaking baking, (FrameDrawPicker Picker, FrameCameras Cameras) steps, RendererStats stats)
{
    /// <summary>
    /// Records the frame's command list: the uploads, a bake slice, the sky, and then the frame itself. Counts its
    /// draw calls while the GPU is measured.
    /// </summary>
    public void Record(in FrameSlot frame, in FrameView view, ViewId image, in FrameDraws draws, bool timed)
    {
        var (stores, stages) = (parts.SceneStores, parts.FrameStages);
        long issued = DrawCallCount.Issued;
        var list = Begin();
        // One top-level structure a frame, shared by the trace debug view and the traced probe updates, made only on
        // a frame that traces something.
        TopLevelStructure? traced = null;
        if (stores.Switches.TraceView || parts.SceneLighting.LightProbes.TracesBatch)
        {
            // After the uploads, so a mesh made this frame is traced this frame. From here until the submit below,
            // nothing may destroy or change a material: see RayTracing.TopLevel.
            traced = stores.Tracing!.TopLevel(Native(list), stages.TraceScene!.Collect(draws.Scene));
        }

        int overlayQuads = stages.FinishStage.UploadOverlay(view.Extras.Overlay);
        stages.FinishStage.UploadMarks(view);
        stages.BlendStage.Upload(view);

        stages.OpaqueStage.UploadDecals();
        stages.Grass.Upload();
        if (timed)
        {
            stages.GpuTimer.Begin(Native(list), stores.Ring.Index);
        }

        RecordBeforePasses(list, frame.Set);

        // Worked out here, just before the frame is recorded, so a frame that is never drawn doesn't move the clock.
        stages.PostStage.StepExposure(view, stores.Switches.Off);
        RecordFrame(list, frame.Set, image, new FrameDraws(draws.Camera, draws.Scene, traced), overlayQuads);
        stages.GpuTimer.End(Native(list));
        stats.DrawCalls = stores.Settings.MeasureGpu ? (int)(DrawCallCount.Issued - issued) : 0;
    }

    // What the frame's passes read, each measured by the timer as a pass of its own: the sky, then the grass.
    private void RecordBeforePasses(CommandList list, DescriptorSet frameSet)
    {
        var stages = parts.FrameStages;

        // A changed sky, redrawn before the frame's passes read it. It waits on the GPU for earlier reads itself, so the
        // bake slice recorded before it traces last frame's sky, a frame behind, which the timer leaves out of the
        // "Sky" pass.
        parts.SceneLighting.EnvironmentSky.RecordFrame(Native(list));
        stages.GpuTimer.Mark(Native(list));

        // The grass's blades, scattered before the shadows and the G-buffer draw them.
        stages.Grass.Record(Native(list), frameSet);
        stages.GpuTimer.Mark(Native(list));
    }

    /// <summary>
    /// Begins the frame's command list, after the writes waiting, with this frame's share of the chunk bakes going up and a
    /// slice of the background bake. The layer ends and submits them; see <see cref="FramePresenter.Submit"/>.
    /// </summary>
    private CommandList Begin()
    {
        var stores = parts.SceneStores;
        var retiring = stores.Retired.AfterRecording;
        var list = stores.Gpu.Bridge.Frames.Begin(stores.Ring.Index, retiring.FreedOthers);
        // The chunk bakes no copy named this frame are let go once it is done.
        baking.ChunkBakes.EndFrame(retiring.FreedTextures, retiring.FreedOthers);
        // After the uploads, so a mesh made this frame is in the bake's scene.
        baking.Background.Slicer.RecordSlice(Native(list));
        return list;
    }

    /// <summary>
    /// Plays what the frame's list holds into its command buffer and returns the buffer, for the work still recorded
    /// into one. See <see cref="Gpu.Vulkan.VulkanFrames.Native"/>.
    /// </summary>
    private CommandBuffer Native(CommandList list) => parts.SceneStores.Gpu.Bridge.Frames.Native(list);

    private void RecordFrame(CommandList list, DescriptorSet frameSet, ViewId image, in FrameDraws draws, int overlayQuads)
    {
        var (stages, targets) = (parts.FrameStages, parts.FrameTargets);
        var gBuffer = targets.GBuffer;

        // Ldr still holds the last frame, so it's kept before this frame draws over it.
        stages.HeldPicture.Record(Native(list), gBuffer);
        RecordScene(list, frameSet, draws);
        var display = (targets.ReadsAntiAliased, parts.SceneStores.Switches.Off);
        stages.ResolveStage.Record(Native(list), frameSet, gBuffer, targets.Upscaling ? (stages.FsrPass, steps.Cameras.FsrFrame, stages.PostStage.Meter.Group) : null, display);
        stages.GpuTimer.Mark(Native(list));
        stages.PostStage.Record(Native(list), frameSet, gBuffer, display);
        stages.FinishStage.Record(Native(list), frameSet, (targets.Surface, image), (gBuffer, stages.HeldPicture.Transition), overlayQuads);
    }

    /// <summary>
    /// Draws and lights the frame's scene into the HDR target. Its shadow draws were picked per cascade by
    /// <see cref="FrameDrawPicker.Select"/>. The whole scene's draws update this frame's batch of light probes and its
    /// reflection probe capture.
    /// </summary>
    private void RecordScene(CommandList list, DescriptorSet frameSet, in FrameDraws draws)
    {
        var (stores, lights, stages) = (parts.SceneStores, parts.SceneLighting, parts.FrameStages);
        var gBuffer = parts.FrameTargets.GBuffer;
        var instances = stores.Frames[stores.Ring.Index].Instances;

        // The lighting pass binds history even before there is any.
        if (!gBuffer.Picture.HistoryReady)
        {
            stores.Context.Api.Transition(Native(list), new ImageTransition(gBuffer.Picture.History.Image, ImageAspectFlags.ColorBit,
                ImageLayout.Undefined, ImageLayout.ShaderReadOnlyOptimal), (SampledStage, SampledAccess), (SampledStage, SampledAccess));
        }

        lights.SunShadows.Record(Native(list), frameSet, instances);
        lights.LocalLightShadows.RecordTiles(Native(list), frameSet, instances);
        stages.GpuTimer.Mark(Native(list));
        lights.SunShadows.Finish(Native(list), frameSet, stages.Grass);
        stages.GpuTimer.Mark(Native(list));
        RecordLightSetup(list, frameSet, draws, instances);
        stages.OpaqueStage.Record(Native(list), gBuffer, frameSet, draws.Camera,
            new OpaqueInputs(instances, baking.Frame, lights.EnvironmentSky.Sh, steps.Cameras.Motion, steps.Picker.CameraChunks, steps.Picker.DepthFirstView));

        // The opaque stage marked the G-buffer's draws and the grass's blades, so this ends the decals.
        stages.GpuTimer.Mark(Native(list));

        stages.OcclusionStage.Record(Native(list), gBuffer, frameSet, stores.Switches.Off, stages.GpuTimer);

        if (stores.Switches.TraceView && draws.Traced is { } scene)
        {
            RecordTraceView(list, gBuffer, frameSet, scene);
            return;
        }

        stages.LightingStage.RecordReflections(Native(list), gBuffer, frameSet, stores.Switches.Off, stages.GpuTimer);
        stages.LightingStage.RecordLighting(Native(list), gBuffer, frameSet, stores.Switches.Off, stages.GpuTimer);
        stages.BlendStage.Record(Native(list), gBuffer, frameSet, draws.Camera, (instances, lights.LightProbes, stages.LightingStage.LightingGroup));
    }

    /// <summary>
    /// Updates the light probes, the reflection probe capture and the planar reflection, sorts the lights into clusters
    /// and fills the volumetric fog, each as a timed pass, ahead of the G-buffer.
    /// </summary>
    private void RecordLightSetup(CommandList list, DescriptorSet frameSet, in FrameDraws draws, InstanceBuffer instances)
    {
        var (lights, timer) = (parts.SceneLighting, parts.FrameStages.GpuTimer);

        // After the lights' tiles, which the probes' captures read for point and spot light shadows.
        lights.LightProbes.Record(Native(list), frameSet, draws.Scene, instances, draws.Traced);
        timer.Mark(Native(list));

        // After the light probes, whose light the capture's surfaces take.
        lights.FrameReflectionCapture.Record(Native(list), frameSet, draws.Scene, instances);
        timer.Mark(Native(list));

        // After the sun's cascades and the light probes, which light the mirror's surfaces.
        lights.Planar.Record(Native(list), frameSet, instances);
        timer.Mark(Native(list));

        if (lights.LocalLightShadows.ClustersNeeded)
        {
            lights.LocalLightShadows.RecordClusters(Native(list), frameSet);
        }

        timer.Mark(Native(list));

        // The clouds need the sky's tables, and the fog and the lighting pass their shadow map and picture.
        lights.CloudStage.Record(Native(list), frameSet);
        timer.Mark(Native(list));

        // The fog's air needs the shadow maps and the light lists, and the lighting pass needs the fog.
        lights.FogStage.Record(Native(list), frameSet);

        timer.Mark(Native(list));
    }

    /// <summary>
    /// The trace debug view writes Hdr in place of lighting, and nothing blends over it. Depth is left read-only as the
    /// transparent pass would leave it, for the passes after. Marks the timer as the passes it stands in for would.
    /// </summary>
    private void RecordTraceView(CommandList list, GBuffer targets, DescriptorSet frameSet, TopLevelStructure scene)
    {
        var (stores, timer) = (parts.SceneStores, parts.FrameStages.GpuTimer);
        timer.Mark(Native(list));
        parts.FrameStages.TraceDebugPass!.Record(Native(list), stores.Ring.Index, scene, (frameSet, stores.Resources.Set), (targets.Hdr, targets.Extent));
        timer.Mark(Native(list));
        timer.Mark(Native(list));
        stores.Context.Api.Transition(Native(list), new ImageTransition(targets.Depth.Image, ImageAspectFlags.DepthBit,
            ImageLayout.ShaderReadOnlyOptimal, ImageLayout.DepthReadOnlyOptimal), (SampledStage, SampledAccess),
            (DepthStages | SampledStage, AccessFlags2.DepthStencilAttachmentReadBit | SampledAccess));
        timer.Mark(Native(list));
    }
}
