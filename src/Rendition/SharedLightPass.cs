using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// Sums the local lights at half resolution (shared_light.frag) for the lighting to share between pixels, drawn
/// through the GPU layer.
/// </summary>
internal sealed class SharedLightPass : IDisposable
{
    // The parts shared_light.frag has: the lights' shadows, their soft filter and the area lights.
    private const LightingParts Parts = LightingParts.LightShadows | LightingParts.SoftShadows | LightingParts.AreaLights;

    private readonly GpuDevice _gpu;
    // The sums' images, one to a binding from 0, as shared_light.frag has them, and the group of them.
    private readonly GroupLayoutId _layout;
    private readonly ImageGroup _images;
    // One pipeline for each mix of the shadow parts, made the first time a frame needs it.
    private readonly PartPipelines<LightingParts, FullscreenPass> _passes;

    public SharedLightPass(GpuDevice gpu, DescriptorKit kit, SamplerId nearest)
    {
        _gpu = gpu;
        _layout = gpu.CreateGroupLayout(KitEntries.Textures(["depthTexture", "normalRoughnessAoTexture", "bakedTexture", "emissiveClearcoatTexture"]));
        _images = new ImageGroup(gpu, nearest);
        _passes = new(
            kept => new FullscreenPass(gpu, "shared_light.frag", [LightingTargets.SharedLightFormat], layouts: [kit.FrameGroup, _layout],
                overrides: LightingCuts.Constants(kept)),
            pass => pass.Dispose());
    }

    /// <summary>
    /// Draws the sums where the targets have room for them and the lighting's <paramref name="kept"/> parts have local
    /// lights and no specular light, which a sum can't carry, and returns whether the lighting shares them. Without
    /// <paramref name="lit"/>, as no light reaches the view, it only makes the pipeline, so the first light to come into
    /// view doesn't wait for it.
    /// </summary>
    public bool Record(CommandList list, GBuffer targets, BindGroupId frame, LightingParts kept, bool lit)
    {
        if (!targets.Lighting.SharesLight || (kept & (LightingParts.LocalLights | LightingParts.Specular)) != LightingParts.LocalLights)
        {
            return false;
        }

        var pass = _passes.For(kept & Parts);
        if (lit)
        {
            pass.Record(list, [new ColorTarget(targets.Lighting.SharedLight.Id, LoadOp.DontCare, default)], [frame, _images.Id], []);
        }

        return true;
    }

    /// <summary>Points the pass at the targets. Makes the bind group again, so it must only be called while the GPU is idle.</summary>
    public void Write(GBuffer targets) =>
        _images.Make(_layout,
        [
            ("depthTexture", targets.Depth.Id),
            ("normalRoughnessAoTexture", targets.Normal.Id),
            ("bakedTexture", targets.Baked.Id),
            ("emissiveClearcoatTexture", targets.Emissive.Id),
        ]);

    public void Dispose()
    {
        _images.Dispose();
        _passes.Dispose();
        _gpu.Destroy(_layout);
    }
}
