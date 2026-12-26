using Rendition.Gpu;
using Rendition.Vulkan;

namespace Rendition.Passes;

/// <summary>
/// Tonemaps the picture, with bloom, the lens flare and the dirt on the lens added, into Ldr. The first pass drawn through the GPU layer:
/// its own images are a bind group made by binding name, and the frame's, the meter's and the grade's sets, which
/// passes that haven't moved still make, are adopted beside it. It keeps one pipeline for each mix of its parts the
/// frames ask for (<see cref="TonemapCuts"/>), all laid out alike, so its groups bind to any.
/// </summary>
internal sealed class TonemapPass : IDisposable
{
    private readonly GroupLayoutId _layout;
    private readonly PartPipelines<TonemapParts, FullscreenPass> _passes;
    private readonly SamplerId _dirtSampler;

    // One group a frame slot, as the dirt on the lens can change between frames, each with the dirt it was made with.
    private readonly (ImageGroup Group, GpuTexture? Dirt)[] _groups = new (ImageGroup, GpuTexture?)[FrameRing.Count];
    private (ViewId Picture, ViewId Bloom, ViewId Flare) _sources;

    public TonemapPass(GpuDevice gpu, DescriptorKit kit, GroupLayoutId meterLayout)
    {
        _dirtSampler = kit.Mip;
        foreach (ref var slot in _groups.AsSpan())
        {
            slot.Group = new ImageGroup(gpu, kit.Linear);
        }

        // Group 1 is the pass's own, one image to a binding from 0, as tonemap.frag has them; the rest are lent by
        // the passes that fill them.
        var layout = gpu.CreateGroupLayout(KitEntries.Textures(["hdrTexture", "bloomTexture", "flareTexture", "dirtTexture"]));
        _layout = layout;
        _passes = new(
            kept => new FullscreenPass(gpu, "tonemap.frag", [GpuFormat.Rgba8UnormSrgb],
                layouts: [kit.FrameGroup, layout, meterLayout, kit.GradeGroup], overrides: TonemapCuts.Constants(kept)),
            pass => pass.Dispose());
    }

    /// <summary>
    /// Points the pass at the picture, bloom and the flare. Lets go of its bind groups, which the next frames make again,
    /// so it must only be called while the GPU is idle, as every caller of <see cref="PostStage.WriteSets"/> is.
    /// </summary>
    public void SetSources(ViewId source, ViewId bloom, ViewId flare)
    {
        _sources = (source, bloom, flare);
        foreach (ref var slot in _groups.AsSpan())
        {
            slot.Group.Dispose();
            slot.Dirt = null;
        }
    }

    /// <summary>
    /// Tonemaps into <paramref name="ldr"/> with the pipeline for <paramref name="kept"/>, reading the frame's, the
    /// meter's and the grade's sets. <paramref name="lens"/> is the texture of the dirt on the lens, or any other when
    /// that part isn't kept, and the frame slot being drawn.
    /// </summary>
    public void Record(
        CommandList list, RenderTarget ldr, TonemapParts kept, (GpuTexture Dirt, int Slot) lens, (BindGroupId Frame, BindGroupId Meter, BindGroupId Grade) sets)
    {
        // The slot's last frame is done by now, so its group is free to be made again. Textures are told apart by
        // object, as a new texture's view can have the handle of one destroyed.
        ref var slot = ref _groups[lens.Slot];
        if (slot.Dirt != lens.Dirt)
        {
            slot.Group.Make(_layout,
            [
                ("hdrTexture", _sources.Picture), ("bloomTexture", _sources.Bloom), ("flareTexture", _sources.Flare),
                new GroupImage("dirtTexture", lens.Dirt.WholeView, _dirtSampler),
            ]);
            slot.Dirt = lens.Dirt;
        }

        _passes.For(kept).Record(list, [new ColorTarget(ldr.Id, LoadOp.DontCare, default)],
            [sets.Frame, slot.Group.Id, sets.Meter, sets.Grade], []);
    }

    public void Dispose()
    {
        foreach (var (group, _) in _groups)
        {
            group.Dispose();
        }

        _passes.Dispose();
    }
}
