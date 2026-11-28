using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Silk.NET.Vulkan;

namespace Rendition.Vulkan;

/// <summary>
/// The six faces a batch of light probes is drawn into, before the fold turns them into tiles: colour and depth,
/// six layers per slot, each slot a 2D array to draw all six at once with multiview. The GPU layer makes them, resting
/// ready for the fold to sample.
/// </summary>
internal sealed class ProbeFaces : IDisposable
{
    /// <summary>How many texels across each captured face is. The probes keep only soft light, so this is plenty.</summary>
    public const uint FaceSize = 16;

    /// <summary>The faces' colour: the light seen in rgb and the distance in alpha.</summary>
    public const Format ColorFormat = Format.R16G16B16A16Sfloat;

    private readonly VulkanGpu _gpu;
    private readonly (TextureId Color, TextureId Depth) _textures;
    private readonly ImageView[] _colorViews;
    private readonly ImageView[] _depthViews;

    /// <summary>Makes faces for <paramref name="slots"/> probes, ready for the fold to sample. Waits for the GPU.</summary>
    public ProbeFaces(VulkanGpu gpu, int slots)
    {
        _gpu = gpu;
        Slots = slots;
        int layers = slots * 6;
        _textures = (
            gpu.CreateTexture(new TextureDescription((int)FaceSize, (int)FaceSize, VulkanFormats.ToGpu(ColorFormat),
                TextureUsage.RenderTarget | TextureUsage.CopyDestination) { Layers = layers }),
            gpu.CreateTexture(new TextureDescription((int)FaceSize, (int)FaceSize, GpuFormat.Depth32Float, TextureUsage.RenderTarget) { Layers = layers }));
        var bridge = gpu.Bridge;
        (Image, DepthImage) = (bridge.ImageOf(_textures.Color), bridge.ImageOf(_textures.Depth));
        ArrayView = bridge.HandleOf(gpu.CreateView(_textures.Color, default));
        _colorViews = new ImageView[slots];
        _depthViews = new ImageView[slots];
        for (int slot = 0; slot < slots; slot++)
        {
            var six = new ViewDescription(BaseLayer: slot * 6, Layers: 6);
            _colorViews[slot] = bridge.HandleOf(gpu.CreateView(_textures.Color, six));
            _depthViews[slot] = bridge.HandleOf(gpu.CreateView(_textures.Depth, six));
        }
    }

    /// <summary>How many probes' faces fit: the rasterized budget.</summary>
    public int Slots { get; }

    /// <summary>Every probe's six faces, six layers per slot of the batch.</summary>
    public Image Image { get; }

    /// <summary>The depth the faces are drawn with, laid out as <see cref="Image"/>.</summary>
    public Image DepthImage { get; }

    /// <summary>Every layer of the faces, for the fold to sample.</summary>
    public ImageView ArrayView { get; }

    /// <summary>The six colour layers of one slot, as a 2D array to draw all six faces at once with multiview.</summary>
    public ImageView ColorView(int slot) => _colorViews[slot];

    /// <summary>The six depth layers of one slot.</summary>
    public ImageView DepthView(int slot) => _depthViews[slot];

    public void Dispose()
    {
        _gpu.Destroy(_textures.Color);
        _gpu.Destroy(_textures.Depth);
    }
}
