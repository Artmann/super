using Rendition.Gpu;
using Rendition.Vulkan;

namespace Rendition.Passes;

/// <summary>The soft glow around bright things: the picture, blurred wide by a <see cref="BlurChain"/>.</summary>
internal sealed class BloomPass : IDisposable
{
    private const int Levels = 5;

    private readonly GpuDevice _gpu;
    private readonly BlurPasses _passes;
    private BlurChain _chain;

    public BloomPass(GpuDevice gpu, ViewId hdr, GpuExtent extent)
    {
        _gpu = gpu;
        _passes = new BlurPasses(gpu);
        _chain = new BlurChain(gpu, _passes, hdr, extent, Levels);
    }

    public ViewId Result => _chain.Result;

    /// <summary>Remakes the targets for a new window size. Frames still in flight must have finished.</summary>
    public void Resize(ViewId hdr, GpuExtent extent)
    {
        _chain.Dispose();
        _chain = new BlurChain(_gpu, _passes, hdr, extent, Levels);
    }

    /// <summary>Reads a different HDR image from the next frame on. Frames still in flight must have finished.</summary>
    public void SetSource(ViewId hdr) => _chain.SetSource(hdr);

    /// <summary>
    /// Records bloom, or leaves it out of this frame when <paramref name="off"/> holds <see cref="RenderEffects.Bloom"/>.
    /// Left out, nothing reads <see cref="Result"/>, but tonemapping still binds it, and it rests ready to sample as the layer leaves it.
    /// Expects the HDR image to be ready for sampling.
    /// </summary>
    public void Record(CommandList list, RenderEffects off)
    {
        if (!off.HasFlag(RenderEffects.Bloom))
        {
            _chain.Record(list);
        }
    }

    public void Dispose()
    {
        _chain.Dispose();
        _passes.Dispose();
    }
}
