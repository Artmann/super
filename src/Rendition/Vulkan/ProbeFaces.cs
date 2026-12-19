using Rendition.Gpu;
using Rendition.Passes;

namespace Rendition.Vulkan;

/// <summary>
/// The six faces a batch of light probes is drawn into, before the fold turns them into tiles: colour and depth,
/// six layers per slot. With multiview each slot has views to draw a few of its faces at once, and a light batch is drawn
/// in one pass into a <see cref="Strip"/> instead, which the fold reads from there. Without, as in the browser, every
/// face of the batch is drawn in one pass into an <see cref="Atlas"/> and copied into its layer, since a pass a face
/// would be hundreds of passes a frame. The GPU layer makes them, resting ready for the fold to sample.
/// </summary>
internal sealed class ProbeFaces : IDisposable
{
    /// <summary>How many texels across each captured face is. The probes keep only soft light, so this is plenty.</summary>
    public const uint FaceSize = 16;

    /// <summary>The faces' colour: the light seen in rgb and the distance in alpha.</summary>
    public const GpuFormat ColorFormat = GpuFormat.Rgba16Float;

    private readonly GpuDevice _gpu;
    private readonly (TextureId Color, TextureId Depth) _textures;
    private readonly CubeViews[] _views;

    /// <summary>Makes faces for <paramref name="slots"/> probes, ready for the fold to sample. Waits for the GPU.</summary>
    public ProbeFaces(GpuDevice gpu, int slots)
    {
        _gpu = gpu;
        Slots = slots;
        int layers = slots * 6;
        _textures = (
            gpu.CreateTexture(new TextureDescription((int)FaceSize, (int)FaceSize, ColorFormat,
                TextureUsage.RenderTarget | TextureUsage.CopyDestination) { Layers = layers }),
            gpu.CreateTexture(new TextureDescription((int)FaceSize, (int)FaceSize, GpuFormat.Depth32Float, TextureUsage.RenderTarget) { Layers = layers }));
        ArrayView = gpu.CreateView(_textures.Color, default);
        if (gpu.Abilities.Multiview)
        {
            _views = new CubeViews[slots];
            for (int slot = 0; slot < slots; slot++)
            {
                _views[slot] = CubeViews.Of(gpu, _textures, slot * 6);
            }

            const int Layers = CubeViews.MultiviewFaces;
            int across = (int)FaceSize * slots * (6 / Layers);
            var strip = (
                gpu.CreateTexture(new TextureDescription(across, (int)FaceSize, ColorFormat, TextureUsage.RenderTarget) { Layers = Layers }),
                gpu.CreateTexture(new TextureDescription(across, (int)FaceSize, GpuFormat.Depth32Float, TextureUsage.RenderTarget) { Layers = Layers }));
            var drawn = new ViewDescription(Mips: 1, Layers: Layers);
            Strip = new FaceStrip(
                strip.Item1, strip.Item2, gpu.CreateView(strip.Item1, drawn), gpu.CreateView(strip.Item2, drawn), gpu.CreateView(strip.Item1, default));
            return;
        }

        _views = [];
        int width = (int)FaceSize * 6;
        int height = (int)FaceSize * slots;
        var color = gpu.CreateTexture(new TextureDescription(width, height, ColorFormat, TextureUsage.RenderTarget | TextureUsage.CopySource));
        var depth = gpu.CreateTexture(new TextureDescription(width, height, GpuFormat.Depth32Float, TextureUsage.RenderTarget));
        Atlas = new FaceAtlas(color, depth, gpu.CreateView(color, default), gpu.CreateView(depth, default));
    }

    /// <summary>How many probes' faces fit: the rasterized budget.</summary>
    public int Slots { get; }

    /// <summary>Every probe's six faces' colour, six layers per slot of the batch.</summary>
    public TextureId Color => _textures.Color;

    /// <summary>Every layer of the faces, for the fold to sample.</summary>
    public ViewId ArrayView { get; }

    /// <summary>
    /// Where the faces are drawn on a device without multiview: one row a slot, its six faces side by side, then each
    /// copied into its layer. Null with multiview, which draws into <see cref="Views"/> instead.
    /// </summary>
    public FaceAtlas? Atlas { get; }

    /// <summary>The colour and depth views one slot's six faces are drawn into, with multiview.</summary>
    public CubeViews Views(int slot) => _views[slot];

    /// <summary>
    /// Where a light batch is drawn with multiview: <see cref="CubeViews.MultiviewFaces"/> layers, and the slots side by
    /// side along them, 6 / MultiviewFaces columns each, so the batch takes one pass instead of a pass a probe. Face f of
    /// slot s is in column s × 6 / MultiviewFaces + f / MultiviewFaces, layer f % MultiviewFaces. Null without multiview.
    /// </summary>
    public FaceStrip? Strip { get; }

    /// <summary>Copies each of the first <paramref name="slots"/> rows of the <see cref="Atlas"/> into the slot's six layers, between passes.</summary>
    public void CopyFromAtlas(CommandList list, int slots)
    {
        if (Atlas is not { } atlas)
        {
            throw new InvalidOperationException("The faces have no atlas to copy from, as the device draws them with multiview.");
        }

        int size = (int)FaceSize;
        for (int slot = 0; slot < slots; slot++)
        {
            for (int face = 0; face < 6; face++)
            {
                list.Copy(
                    new TextureCopy(atlas.Color, 0, face * size, slot * size, size, size, 0, 1),
                    new TextureCopy(_textures.Color, 0, 0, 0, size, size, slot * 6 + face, 1));
            }
        }
    }

    public void Dispose()
    {
        _gpu.Destroy(_textures.Color);
        _gpu.Destroy(_textures.Depth);
        if (Atlas is { } atlas)
        {
            _gpu.Destroy(atlas.Color);
            _gpu.Destroy(atlas.Depth);
        }

        if (Strip is { } strip)
        {
            _gpu.Destroy(strip.Color);
            _gpu.Destroy(strip.Depth);
        }
    }
}

/// <summary>
/// The textures a light batch's faces are drawn into side by side with multiview, the colour and depth views drawn
/// into, and the view of the colour's layers the fold samples.
/// </summary>
internal readonly record struct FaceStrip(TextureId Color, TextureId Depth, ViewId ColorView, ViewId DepthView, ViewId ArrayView);

/// <summary>The textures probe faces are drawn into side by side on a device without multiview, and their views.</summary>
internal readonly record struct FaceAtlas(TextureId Color, TextureId Depth, ViewId ColorView, ViewId DepthView);
