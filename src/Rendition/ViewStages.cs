using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// The stages one view owns, since their sets read its targets and they keep its history: the occlusion, the capture
/// of what the camera saw, the lighting, the fog's scattering, anti-aliasing, the lens, bloom and tonemapping, and the picture a transition
/// holds. The stages every view shares are in <see cref="FrameStages"/>.
/// </summary>
internal sealed class ViewStages
{
    public ViewStages(SceneStores stores, SceneLighting lights, GpuTimer timer, GBuffer targets)
    {
        var kit = stores.Kit;
        OcclusionStage = new OcclusionStage(stores.Gpu, kit);
        OccluderCapture = new OccluderCapture(stores.Gpu, kit.Nearest);
        LightingStage = new LightingStage(stores.Gpu, kit,
            new LightingStage.Sources(stores.Resources, lights.EnvironmentSky.Map, lights.ReflectionProbes, lights.ProbeVolume, lights.ShadowPass, lights.Planar));
        FogScatter = new FogScatterPass(stores.Gpu, kit);
        ResolveStage = new ResolveStage(stores.Gpu, kit);
        // Bloom and tonemapping start out reading the anti-aliased image.
        PostStage = new PostStage(stores.Gpu, kit, timer, targets, (targets.Picture.Resolved.Id, () => stores.Vulkan?.ShaderReloads ?? 0));
        HeldPicture = new HeldPicture();
    }

    /// <summary>The screen-space occlusion and bounce.</summary>
    public OcclusionStage OcclusionStage { get; }

    /// <summary>What the camera saw, read back so later frames leave out what lies behind it.</summary>
    public OccluderCapture OccluderCapture { get; }

    /// <summary>The outlines round what the camera left out for being hidden, for <see cref="DebugView.Hidden"/>.</summary>
    public HiddenMarks Hidden { get; } = new();

    /// <summary>The screen-space reflections and the lighting pass.</summary>
    public LightingStage LightingStage { get; }

    /// <summary>The blur of what the fog hides, over the lit scene.</summary>
    public FogScatterPass FogScatter { get; }

    /// <summary>Anti-aliasing, by TAA or FSR.</summary>
    public ResolveStage ResolveStage { get; }

    /// <summary>The lens, bloom, the exposure meter and tonemapping.</summary>
    public PostStage PostStage { get; }

    /// <summary>The picture kept while a transition shows it.</summary>
    public HeldPicture HeldPicture { get; }

    /// <summary>Points the view's stages at its targets, the shadow maps and what tonemapping and bloom read.</summary>
    public void WriteSets(GBuffer targets, ViewId shadows, ViewId displaySource)
    {
        OcclusionStage.WriteSets(targets, targets.Depth.Id, targets.Normal.Id, shadows);
        OccluderCapture.SetDepth(targets.Depth.Id);
        LightingStage.WriteSets(targets, shadows);
        FogScatter.SetTargets(targets);
        ResolveStage.WriteSet(targets);
        PostStage.WriteSets(displaySource, targets);
    }

    /// <summary>
    /// Takes a picture camera's lit picture to its display colours: scattered by the fog, anti-aliased by TAA and tonemapped.
    /// </summary>
    public void RecordPicture(CommandList list, BindGroupId group, GBuffer targets, (bool AntiAliased, RenderEffects Off) display)
    {
        FogScatter.Record(list, group);
        ResolveStage.Record(list, group, targets, fsr: null, display);
        PostStage.Record(list, group, targets, display);
    }

    /// <summary>Frees the stages from tonemapping back to the occlusion.</summary>
    public void Dispose()
    {
        PostStage.Dispose();
        ResolveStage.Dispose();
        FogScatter.Dispose();
        LightingStage.Dispose();
        OccluderCapture.Dispose();
        OcclusionStage.Dispose();
    }
}
