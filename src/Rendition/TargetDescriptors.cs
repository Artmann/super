using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// Points the passes that read the render targets, the shadow maps and the light probes at them, after any of them
/// is made again.
/// </summary>
internal static class TargetDescriptors
{
    /// <summary>Points the fullscreen passes at the current render targets.</summary>
    public static void Write(SceneStores stores, (SceneLighting Lights, FrameStages Stages) passes, FrameTargets targets)
    {
        var (lights, stages) = passes;
        var gBuffer = targets.GBuffer;
        stages.OpaqueStage.WriteTargets(gBuffer);

        stages.OcclusionStage.WriteSets(gBuffer, gBuffer.Depth.Id, gBuffer.Normal.Id, lights.ShadowPass.Target.Id);
        stages.LightingStage.WriteSets(gBuffer, lights.ShadowPass.Target.Id);
        WriteBlendSets(stores, passes, gBuffer);
        WriteDisplaySets(stores, passes, targets);
    }

    // The reflection probe capture's and the mirror's sets, and what blends over the lit image: glass and particles.
    private static void WriteBlendSets(SceneStores stores, (SceneLighting Lights, FrameStages Stages) passes, GBuffer gBuffer)
    {
        var (lights, stages) = passes;
        var map = lights.EnvironmentSky.Map;
        var volume = lights.LightProbes.Volume;
        lights.FrameReflectionCapture.Pass.WriteSet(volume.Atlases.IrradianceView, volume.Atlases.DepthView, map.Irradiance);
        lights.Planar.WriteSet(new LitCaptureTextures(volume.Atlases.IrradianceView, volume.Atlases.DepthView, lights.ShadowPass.Target.Id, map.Irradiance));

        stages.Overhead.WriteSet(new LitCaptureTextures(volume.Atlases.IrradianceView, volume.Atlases.DepthView, lights.ShadowPass.Target.Id));

        stages.BlendStage.WriteTargets(gBuffer, lights.ShadowPass.Target.Id, map, lights.Planar.Picture.Color);
    }

    // From anti-aliasing to the window: anti-aliasing, tonemapping, the meter and the finish, the volumetric fog and the clouds.
    private static void WriteDisplaySets(SceneStores stores, (SceneLighting Lights, FrameStages Stages) passes, FrameTargets targets)
    {
        var (lights, stages) = passes;
        var map = lights.EnvironmentSky.Map;
        stages.ResolveStage.WriteSet(targets.GBuffer);
        stages.PostStage.WriteSets(targets.DisplaySource, targets.GBuffer);
        stages.FinishStage.WriteSet(targets.GBuffer);

        var probes = lights.LightProbes.Volume.Atlases;
        lights.FogStage.SetSources(new FogSources(lights.ShadowPass.Target.Id, map.Background, probes.IrradianceView, probes.DepthView));
        stores.Frames.WriteVolumetric(lights.FogStage.Result);

        lights.CloudStage.SetSources(map.SkyView);
        stores.Frames.WriteClouds(lights.CloudStage.Shadow, lights.CloudStage.Picture);
        stages.PostStage.Flare.SetClouds(lights.CloudStage.Picture);
    }
}
