using Rendition.Gpu;
using Rendition.Vulkan;

namespace Rendition.Passes;

/// <summary>
/// Draws the finished picture, or the held one while a transition shows it, into the window's image, through the
/// GPU layer. The surface holds the image's layout, and <see cref="FinishStage"/> draws the marks and the overlay into
/// the same image after. Picture cameras draw their own finish through one made for their format, each with sources
/// of its own.
/// </summary>
internal sealed class FinishPass : IDisposable
{
    private readonly GpuDevice _gpu;
    // Lives as long as the device, like every sampler.
    private readonly SamplerId _sampler;
    private readonly FullscreenPass _pass;
    private readonly ImageGroup _sources;
    private readonly ResourceTable _resources;

    public FinishPass(GpuDevice gpu, DescriptorKit kit, (GpuFormat Format, ResourceTable Resources) window)
    {
        _gpu = gpu;
        _resources = window.Resources;
        _sampler = gpu.CreateSampler(new SamplerDescription(SamplerFilter.Linear));
        _sources = new ImageGroup(gpu, _sampler);
        // Group 1 is the pass's own, laid out from finish.frag; the frame's set and the window's resources are lent.
        _pass = new FullscreenPass(gpu, "finish.frag", [window.Format],
            layouts: [kit.FrameGroup, default, window.Resources.Group.Layout]);
    }

    /// <summary>
    /// Points the pass at the finished picture and the held one. Makes its bind group again, so it must only be
    /// called while the GPU is idle.
    /// </summary>
    public void SetSources(ViewId picture, ViewId held) =>
        _sources.Make(_pass.Pipeline, 1, [("sourceTexture", picture), ("heldTexture", held)]);

    /// <summary>
    /// Makes sources of their own for a picture that holds nothing for a transition, for <see cref="RecordFrom"/>.
    /// The caller frees them. While the GPU is idle.
    /// </summary>
    public ImageGroup SourcesFor(ViewId picture)
    {
        var sources = new ImageGroup(_gpu, _sampler);
        sources.Make(_pass.Pipeline, 1, [("sourceTexture", picture), ("heldTexture", picture)]);
        return sources;
    }

    /// <summary>
    /// Draws into the surface's acquired image, which must already be a colour attachment, reading the frame's set and
    /// the window's resources.
    /// </summary>
    public void Record(
        CommandList list, ViewId surface, BindGroupId frameSet, ReadOnlySpan<byte> constants) =>
        RecordFrom(list, surface, frameSet, _sources.Id, constants);

    /// <summary>Draws into <paramref name="target"/> from <paramref name="sources"/>, as <see cref="SourcesFor"/> made them.</summary>
    public void RecordFrom(
        CommandList list, ViewId target, BindGroupId frameSet, BindGroupId sources, ReadOnlySpan<byte> constants)
    {
        _pass.Record(list, [new ColorTarget(target, LoadOp.DontCare, default)],
            [frameSet, sources, _resources.GroupFor(_pass.Pipeline, 2)], constants);
    }

    public void Dispose()
    {
        _sources.Dispose();
        _pass.Dispose();
    }
}
