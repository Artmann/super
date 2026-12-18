using Rendition.Gpu;

namespace Rendition.Passes;

/// <summary>
/// A texture of the GPU layer whose mips <see cref="MipDraws"/> fills: its format, the size of its first mip, and how
/// many mips and layers it has.
/// </summary>
internal readonly record struct MipImage(GpuFormat Format, GpuExtent Extent, uint Mips, uint Layers, TextureId Texture);

/// <summary>
/// Fills a texture's mips by drawing each from the one above through the GPU layer, which WebGPU can do too, as it has
/// no blits. Glass looks through such a copy of the scene, the planar reflection blurs its mirror picture with one, and
/// the sky's and the reflection probes' cubes are blurred from theirs. Where the device has multiview, a texture of
/// several layers has every layer of a mip drawn in one pass, as a pass a layer costs more than the drawing does.
/// </summary>
internal sealed class MipDraws : IDisposable
{
    private readonly GpuDevice _gpu;
    private readonly FullscreenPass _pass;
    private readonly uint _mips;

    // One view of each mip of each layer, a layer's mips together, to be drawn to, or with multiview one view of each
    // mip covering every layer. They go with their texture.
    private readonly ViewId[] _targets;

    // The group that samples each view, for drawing the mip below it. The last mip of a layer has none.
    private readonly BindGroupId[] _sources;

    // The group that samples the picture copied into the first mip before halving, when there is one.
    private readonly BindGroupId _copy;

    /// <summary>
    /// Makes the views of <paramref name="image"/>'s mips to draw them. With <paramref name="copyFrom"/>, a view of a
    /// picture the size of the first mip, <see cref="Record"/> copies that into the first mip of the first layer first.
    /// </summary>
    public MipDraws(GpuDevice gpu, MipImage image, ViewId copyFrom = default)
    {
        _gpu = gpu;
        _mips = image.Mips;
        // Every layer at once draws the first mip of each layer when it copies, so it only halves.
        int together = gpu.Abilities.Multiview && image.Layers > 1 && copyFrom.Value == 0 ? (int)image.Layers : 1;
        _pass = together > 1
            ? new FullscreenPass(gpu, "mip_down_layers.frag", [image.Format], views: together)
            : new FullscreenPass(gpu, "mip_down.frag", [image.Format]);
        int count = (int)(image.Mips * image.Layers) / together;
        _targets = new ViewId[count];
        _sources = new BindGroupId[count];
        var linear = gpu.CreateSampler(new SamplerDescription(SamplerFilter.Linear));
        for (int i = 0; i < count; i++)
        {
            int layer = i / (int)image.Mips;
            int mip = i % (int)image.Mips;
            _targets[i] = gpu.CreateView(image.Texture, new ViewDescription(BaseMip: mip, Mips: 1, BaseLayer: layer, Layers: together));
            if (mip + 1 < image.Mips)
            {
                _sources[i] = gpu.CreateBindGroup(_pass.Pipeline, 0, [Bind.Image("sourceTexture", _targets[i], linear)]);
            }
        }

        if (copyFrom.Value != 0)
        {
            // Nearest, so each pixel takes exactly the texel under it.
            var nearest = gpu.CreateSampler(new SamplerDescription(SamplerFilter.Nearest));
            _copy = gpu.CreateBindGroup(_pass.Pipeline, 0, [Bind.Image("sourceTexture", copyFrom, nearest)]);
        }
    }

    /// <summary>
    /// Records the copy, if there is one, then each mip of each layer drawn from the one above, a pass each, or a pass
    /// a mip for every layer with multiview, leaving every mip resting ready to sample.
    /// </summary>
    public void Record(CommandList commands)
    {
        if (_copy.Value != 0)
        {
            Draw(commands, 0, _copy);
        }

        for (int i = 0; i < _targets.Length; i++)
        {
            if (i % _mips != 0)
            {
                Draw(commands, i, _sources[i - 1]);
            }
        }
    }

    // Nothing the mip held is kept: every pixel is drawn.
    private void Draw(CommandList commands, int target, BindGroupId source) =>
        _pass.Record(commands, [new ColorTarget(_targets[target], LoadOp.DontCare, default)], [source], []);

    public void Dispose()
    {
        if (_copy.Value != 0)
        {
            _gpu.Destroy(_copy);
        }

        foreach (var source in _sources)
        {
            if (source.Value != 0)
            {
                _gpu.Destroy(source);
            }
        }

        _pass.Dispose();
    }
}
