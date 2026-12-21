using Rendition.Gpu;
using Rendition.Vulkan;

namespace Rendition.Passes;

/// <summary>
/// Tonemaps the picture, with bloom and the lens flare added, into Ldr. The first pass drawn through the GPU layer:
/// its own images are a bind group made by binding name, and the frame's, the meter's and the grade's sets, which
/// passes that haven't moved still make, are adopted beside it. It keeps one pipeline for each mix of its parts the
/// frames ask for (<see cref="TonemapCuts"/>), all laid out alike, so its one group binds to any.
/// </summary>
internal sealed class TonemapPass : IDisposable
{
    private readonly GroupLayoutId _layout;
    private readonly PartPipelines<TonemapParts, FullscreenPass> _passes;
    private readonly ImageGroup _sources;

    public TonemapPass(GpuDevice gpu, DescriptorKit kit, GroupLayoutId meterLayout)
    {
        _sources = new ImageGroup(gpu, gpu.CreateSampler(new SamplerDescription(SamplerFilter.Linear)));
        // Group 1 is the pass's own, one image to a binding from 0, as tonemap.frag has them; the rest are lent by
        // the passes that fill them.
        var layout = gpu.CreateGroupLayout(KitEntries.Textures(["hdrTexture", "bloomTexture", "flareTexture"]));
        _layout = layout;
        _passes = new(
            kept => new FullscreenPass(gpu, "tonemap.frag", [GpuFormat.Rgba8UnormSrgb],
                layouts: [kit.FrameGroup, layout, meterLayout, kit.GradeGroup], overrides: TonemapCuts.Constants(kept)),
            pass => pass.Dispose());
    }

    /// <summary>
    /// Points the pass at the picture, bloom and the flare. Makes its bind group again, so it must only be called
    /// while the GPU is idle, as every caller of <see cref="PostStage.WriteSets"/> is.
    /// </summary>
    public void SetSources(ViewId source, ViewId bloom, ViewId flare) =>
        _sources.Make(_layout, [("hdrTexture", source), ("bloomTexture", bloom), ("flareTexture", flare)]);

    /// <summary>
    /// Tonemaps into <paramref name="ldr"/> with the pipeline for <paramref name="kept"/>, reading the frame's, the
    /// meter's and the grade's sets.
    /// </summary>
    public void Record(CommandList list, RenderTarget ldr, TonemapParts kept, (BindGroupId Frame, BindGroupId Meter, BindGroupId Grade) sets)
    {
        _passes.For(kept).Record(list, [new ColorTarget(ldr.Id, LoadOp.DontCare, default)],
            [sets.Frame, _sources.Id, sets.Meter, sets.Grade], []);
    }

    public void Dispose()
    {
        _sources.Dispose();
        _passes.Dispose();
    }
}
