using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Silk.NET.Vulkan;

namespace Rendition.Vulkan;

/// <summary>
/// An image a pass draws into and a later pass samples from. The frame's targets are made by the GPU layer, and
/// <see cref="Id"/> and <see cref="LayerIds"/> draw to them; baking makes its own on its threads, outside the layer.
/// Either way the Vulkan handles are here for the code that isn't on the layer yet.
/// </summary>
internal sealed unsafe class RenderTarget : IDisposable
{
    private readonly VulkanContext? _context;
    private readonly GpuAllocation _allocation;
    private readonly (VulkanGpu? Gpu, TextureId Texture) _layer;

    // The layer that adopted a target made outside it, so passes on the layer can bind it by Id.
    private readonly VulkanGpu? _adopter;

    public readonly Image Image;

    /// <summary>Covers every layer, as a 2D array when there is more than one.</summary>
    public readonly ImageView View;

    /// <summary>One 2D view per layer, for rendering into that layer alone.</summary>
    public readonly ImageView[] LayerViews;

    /// <summary>The layer's view of every layer and mip, as <see cref="View"/>; none for a target made outside the layer and not adopted.</summary>
    public readonly ViewId Id;

    /// <summary>The layer's view of each layer's first mip, as <see cref="LayerViews"/>; empty for a target made outside the layer.</summary>
    public readonly ViewId[] LayerIds = [];

    public readonly GpuFormat Format;

    /// <summary>The size of the first mip.</summary>
    public readonly GpuExtent Extent;

    /// <summary>How many mip levels the image has. <see cref="View"/> covers them all.</summary>
    public readonly uint Mips;

    public readonly ImageAspectFlags Aspect;

    /// <summary>The layer's texture, for copies on the layer; none for a target made outside the layer.</summary>
    public TextureId Texture => _layer.Texture;

    /// <summary>
    /// Makes the target through the layer, which leaves it ready to be sampled. A <paramref name="cube"/> one can be
    /// viewed as cubes too, from the image.
    /// </summary>
    public RenderTarget(VulkanGpu gpu, GpuFormat format, GpuExtent extent, TextureUsage usage, uint layers = 1, uint mips = 1, bool cube = false)
    {
        Format = format;
        Extent = extent;
        Mips = mips;
        Aspect = format == GpuFormat.Depth32Float ? ImageAspectFlags.DepthBit : ImageAspectFlags.ColorBit;
        var texture = gpu.CreateTexture(new TextureDescription((int)extent.Width, (int)extent.Height, format, usage)
        {
            Layers = (int)layers,
            Mips = (int)mips,
            Cube = cube,
        });
        _layer = (gpu, texture);
        Image = gpu.Bridge.ImageOf(texture);
        Id = gpu.CreateView(texture, default);
        View = gpu.Bridge.HandleOf(Id);
        LayerIds = new ViewId[layers];
        LayerViews = new ImageView[layers];
        for (int layer = 0; layer < layers; layer++)
        {
            LayerIds[layer] = gpu.CreateView(texture, new ViewDescription(Mips: 1, BaseLayer: layer, Layers: 1));
            LayerViews[layer] = gpu.Bridge.HandleOf(LayerIds[layer]);
        }
    }

    /// <summary>
    /// Makes the image and its views outside the layer, for baking. With <paramref name="flags"/> such as
    /// <see cref="ImageCreateFlags.CreateCubeCompatibleBit"/>, the caller can make views of other kinds of it too. Given
    /// an <paramref name="adopter"/>, that layer adopts <see cref="View"/> as <see cref="Id"/>, bound as resting ready to
    /// sample, for a pass on the layer to read a target its owner still moves by hand.
    /// </summary>
    public RenderTarget(
        VulkanContext context, GpuFormat format, GpuExtent extent, ImageUsageFlags usage, ImageAspectFlags aspect, uint layers = 1, uint mips = 1,
        SampleCountFlags samples = SampleCountFlags.Count1Bit, ImageCreateFlags flags = ImageCreateFlags.None, VulkanGpu? adopter = null)
    {
        _context = context;
        Format = format;
        Extent = extent;
        Aspect = aspect;
        Mips = mips;
        var api = context.Api;

        var imageInfo = new ImageCreateInfo
        {
            SType = StructureType.ImageCreateInfo,
            Flags = flags,
            ImageType = ImageType.Type2D,
            Format = VulkanFormats.Of(format),
            Extent = new Extent3D(extent.Width, extent.Height, 1),
            MipLevels = mips,
            ArrayLayers = layers,
            Samples = samples,
            Tiling = ImageTiling.Optimal,
            Usage = usage | ImageUsageFlags.SampledBit,
            SharingMode = SharingMode.Exclusive,
            InitialLayout = ImageLayout.Undefined,
        };
        api.CreateImage(context.Device, &imageInfo, null, out Image).Check();
        _allocation = BindMemory(context, Image);

        var viewInfo = new ImageViewCreateInfo
        {
            SType = StructureType.ImageViewCreateInfo,
            Image = Image,
            ViewType = layers > 1 ? ImageViewType.Type2DArray : ImageViewType.Type2D,
            Format = VulkanFormats.Of(format),
            SubresourceRange = new ImageSubresourceRange(aspect, 0, mips, 0, layers),
        };
        api.CreateImageView(context.Device, &viewInfo, null, out View).Check();
        LayerViews = CreateLayerViews(context, viewInfo, layers);
        (_adopter, Id) = (adopter, Adopt(adopter, View));
    }

    // The caller moves the image itself, so the layer is told of the view alone and never moves it.
    private static ViewId Adopt(VulkanGpu? adopter, ImageView view) =>
        adopter is null ? default : adopter.Bridge.Adopt(new AdoptedView(view, default, default));

    private static GpuAllocation BindMemory(VulkanContext context, Image image)
    {
        context.Api.GetImageMemoryRequirements(context.Device, image, out var requirements);
        var allocation = context.Memory.AllocateImage(requirements, MemoryPropertyFlags.DeviceLocalBit);
        context.Api.BindImageMemory(context.Device, image, allocation.Memory, allocation.Offset).Check();
        return allocation;
    }

    // One 2D view of each layer, like the view of them all but for its single layer and first mip.
    private static ImageView[] CreateLayerViews(VulkanContext context, ImageViewCreateInfo viewInfo, uint layers)
    {
        var views = new ImageView[layers];
        var aspect = viewInfo.SubresourceRange.AspectMask;
        for (uint layer = 0; layer < layers; layer++)
        {
            viewInfo.ViewType = ImageViewType.Type2D;
            viewInfo.SubresourceRange = new ImageSubresourceRange(aspect, 0, 1, layer, 1);
            context.Api.CreateImageView(context.Device, &viewInfo, null, out views[layer]).Check();
        }

        return views;
    }

    public void Dispose()
    {
        if (_layer.Gpu is { } gpu)
        {
            gpu.Destroy(_layer.Texture);
            return;
        }

        _adopter?.Bridge.Release(Id);
        var context = _context!;
        foreach (var view in LayerViews)
        {
            context.Api.DestroyImageView(context.Device, view, null);
        }

        context.Api.DestroyImageView(context.Device, View, null);
        context.Api.DestroyImage(context.Device, Image, null);
        context.Memory.Free(_allocation);
    }
}
