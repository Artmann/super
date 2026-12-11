using Rendition.Gpu;
using Rendition.Passes;

namespace Rendition;

/// <summary>
/// The planar reflection's picture: two layers of one HDR array, the lit colour and how high each surface stands over
/// the plane, with up to <see cref="MaxMips"/> mips, and a depth buffer. All are textures of the GPU layer, which rest
/// ready to sample from the start and are moved to drawing and back by the passes. See <see cref="PlanarStage"/>.
/// </summary>
internal sealed class MirrorTargets : IDisposable
{
    /// <summary>How many mips at most the picture is halved into: enough blur for a rough puddle.</summary>
    public const uint MaxMips = 7;

    private const int Layers = 2;

    private readonly GpuDevice _gpu;
    private readonly (TextureId Color, TextureId Depth) _textures;

    // What halves both layers into their mips.
    private readonly MipDraws? _mips;

    /// <summary>Makes both layers with their mips, and the depth, at this extent.</summary>
    public MirrorTargets(GpuDevice gpu, GpuExtent extent, bool mipmaps = true)
    {
        _gpu = gpu;
        Extent = extent;
        Mips = mipmaps ? Math.Min(MaxMips, (uint)Math.Log2(Math.Max(extent.Width, extent.Height)) + 1) : 1;
        var (width, height) = ((int)extent.Width, (int)extent.Height);
        _textures = (
            gpu.CreateTexture(new TextureDescription(width, height, GBuffer.HdrFormat, TextureUsage.RenderTarget)
            {
                Layers = Layers, Mips = (int)Mips,
            }),
            gpu.CreateTexture(new TextureDescription(width, height, GpuFormat.Depth32Float, TextureUsage.RenderTarget)));
        Id = gpu.CreateView(_textures.Color, new ViewDescription(Array: true));
        LayerViews = [Layer(0), Layer(1)];
        Depth = gpu.CreateView(_textures.Depth, default);
        if (Mips > 1)
        {
            _mips = new MipDraws(gpu, new MipImage(GBuffer.HdrFormat, extent, Mips, Layers, _textures.Color));
        }
    }

    public GpuExtent Extent { get; }

    /// <summary>Both layers with their mips, as the lighting pass samples them.</summary>
    public ViewId Id { get; }

    /// <summary>The picture's mip count.</summary>
    public uint Mips { get; }

    /// <summary>Each layer's first mip, which <see cref="MirrorPipeline"/> draws into at once.</summary>
    public ViewId[] LayerViews { get; }

    /// <summary>The depth the mirror tests against while it draws.</summary>
    public ViewId Depth { get; }

    /// <summary>Whether the picture was last drawn with nothing in it. New targets hold no picture yet.</summary>
    public bool Empty { get; set; }

    /// <summary>Halves both layers down their mips once drawing has ended, leaving the picture ready to sample.</summary>
    public void Finish(CommandList list) => _mips?.Record(list);

    private ViewId Layer(int layer) => _gpu.CreateView(_textures.Color, new ViewDescription(Mips: 1, BaseLayer: layer, Layers: 1));

    /// <summary>Destroys the picture, its depth and every view of them.</summary>
    public void Dispose()
    {
        _mips?.Dispose();
        _gpu.Destroy(_textures.Color);
        _gpu.Destroy(_textures.Depth);
    }
}
