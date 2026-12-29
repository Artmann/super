using Rendition.Gpu;
using Rendition.Vulkan;

namespace Rendition.Passes;

/// <summary>The two passes a <see cref="BlurChain"/> is drawn with, which halve an image and add the halves back together.</summary>
internal sealed class BlurPasses : IDisposable
{
    public BlurPasses(GpuDevice gpu)
    {
        Down = new FullscreenPass(gpu, "bloom_down.frag", [GBuffer.HdrFormat]);
        Up = new FullscreenPass(gpu, "bloom_up.frag", [GBuffer.HdrFormat]);
        Sampler = gpu.CreateSampler(new SamplerDescription(SamplerFilter.Linear));
    }

    public FullscreenPass Down { get; }

    public FullscreenPass Up { get; }

    public SamplerId Sampler { get; }

    public void Dispose()
    {
        Up.Dispose();
        Down.Dispose();
    }
}

/// <summary>
/// A wide blur for little work: it shrinks an image step by step and adds the steps back together. Each step down
/// halves the size, and each step up but the last has a target the size of the step down it matches. Alpha is blurred
/// like the colours, so premultiplied colour stays premultiplied.
/// </summary>
internal sealed class BlurChain : IDisposable
{
    private readonly BlurPasses _passes;
    private readonly RenderTarget[] _down;
    private readonly RenderTarget[] _up;
    private readonly ImageGroup[] _downGroups;
    private readonly ImageGroup[] _upGroups;

    /// <summary>A chain of at least 2 <paramref name="levels"/> that blurs <paramref name="source"/>, <paramref name="extent"/> in size.</summary>
    public BlurChain(GpuDevice gpu, BlurPasses passes, ViewId source, GpuExtent extent, int levels)
    {
        _passes = passes;
        _down = new RenderTarget[levels];
        _up = new RenderTarget[levels - 1];
        _downGroups = new ImageGroup[levels];
        _upGroups = new ImageGroup[levels - 1];
        for (int i = 0; i < levels; i++)
        {
            var size = new GpuExtent(Math.Max(extent.Width >> (i + 1), 1), Math.Max(extent.Height >> (i + 1), 1));
            _down[i] = Create(gpu, size);
            _downGroups[i] = new ImageGroup(gpu, passes.Sampler);
            _downGroups[i].Make(passes.Down.Pipeline, 0, [("sourceTexture", i == 0 ? source : _down[i - 1].Id)]);
            if (i < levels - 1)
            {
                _up[i] = Create(gpu, size);
            }
        }

        for (int i = 0; i < levels - 1; i++)
        {
            // Each step up reads its own level and the wider one below.
            var wide = i == levels - 2 ? _down[i + 1].Id : _up[i + 1].Id;
            _upGroups[i] = new ImageGroup(gpu, passes.Sampler);
            _upGroups[i].Make(passes.Up.Pipeline, 0, [("sharpTexture", _down[i].Id), ("wideTexture", wide)]);
        }
    }

    /// <summary>The blurred image, half the size of the source.</summary>
    public ViewId Result => _up[0].Id;

    /// <summary>Reads a different image of the same size from the next frame on. Frames still in flight must have finished.</summary>
    public void SetSource(ViewId source) => _downGroups[0].Make(_passes.Down.Pipeline, 0, [("sourceTexture", source)]);

    /// <summary>Records the blur. The source must be ready to sample, and <see cref="Result"/> is left ready to.</summary>
    public void Record(CommandList list)
    {
        for (int i = 0; i < _down.Length; i++)
        {
            _passes.Down.Record(list, [new ColorTarget(_down[i].Id, LoadOp.DontCare, default)], [_downGroups[i].Id], []);
        }

        for (int i = _up.Length - 1; i >= 0; i--)
        {
            _passes.Up.Record(list, [new ColorTarget(_up[i].Id, LoadOp.DontCare, default)], [_upGroups[i].Id], []);
        }
    }

    public void Dispose()
    {
        foreach (var part in _downGroups.Concat<IDisposable>(_upGroups).Concat(_down).Concat(_up))
        {
            part.Dispose();
        }
    }

    private static RenderTarget Create(GpuDevice gpu, GpuExtent extent) =>
        new(gpu, GBuffer.HdrFormat, extent, TextureUsage.RenderTarget);
}
