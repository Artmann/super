using Rendition.Gpu;
using Rendition.Passes;

namespace Rendition;

/// <summary>
/// What a picture keeps for the stages every view shares that draw over its surfaces: its decals' reads, and what
/// blending glass and particles over it keeps.
/// </summary>
internal sealed class PictureLayers(SceneStores stores, FrameStages stages) : IDisposable
{
    /// <summary>What the picture's decals read.</summary>
    public DecalReads Decals { get; } = new(stores.Gpu, stores.Kit.Nearest);

    /// <summary>What blending glass and particles over the picture keeps.</summary>
    public ViewBlend Blend { get; } = stages.BlendStage.MakeView();

    /// <summary>
    /// Points them at the picture's targets, the shadow maps and the reflection probes. A picture's uniforms have no
    /// mirror, so the window's is bound but never read. While the GPU is idle.
    /// </summary>
    public void WriteSets(GBuffer targets, SceneLighting lights)
    {
        stages.OpaqueStage.WriteTargets(Decals, targets);
        stages.BlendStage.WriteTargets(Blend, targets, lights.ShadowPass.Target.Id, lights.EnvironmentSky.Map, lights.Planar.Picture.Color);
    }

    public void Dispose()
    {
        Blend.Dispose();
        Decals.Dispose();
    }
}
