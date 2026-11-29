using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Rendition.Vulkan;

namespace Rendition.Passes;

/// <summary>
/// What the transparent pass draws over: Hdr, with depth attached read-only, and the copy of the scene glass looks
/// through, drawn with its mips. All are textures of the GPU layer, which moves them between the passes.
/// </summary>
internal sealed class TransparentTargets(VulkanGpu gpu) : IDisposable
{
    // What copies Hdr into the scene copy and halves it, for the targets it was made for. Remade with them.
    private (RenderTarget? For, MipDraws? Draws) _copy;

    /// <summary>Begins a pass over what Hdr holds, with depth loaded read-only, for glass to test against and read.</summary>
    public static void Begin(CommandList commands, GBuffer targets) =>
        commands.BeginRenderPass(
            [new ColorTarget(targets.Hdr.Id, LoadOp.Load, default)],
            new DepthTarget(targets.Depth.Id, LoadOp.Load, 0f, ReadOnly: true));

    /// <summary>
    /// Copies Hdr into the scene copy, then halves it down the mips, each blurrier than the last. Call it between
    /// passes over Hdr.
    /// </summary>
    public void CopyScene(CommandList list, GBuffer targets)
    {
        if (!ReferenceEquals(_copy.For, targets.SceneColor))
        {
            // The old targets are gone, so nothing still reads through these views.
            _copy.Draws?.Dispose();
            var copy = targets.SceneColor;
            _copy = (copy, new MipDraws(gpu, new MipImage(GpuFormat.Rgba16Float, targets.Extent, copy.Mips, 1, copy.Texture), targets.Hdr.Id));
        }

        _copy.Draws!.Record(list);
    }

    public void Dispose() => _copy.Draws?.Dispose();
}
