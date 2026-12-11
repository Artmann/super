using Rendition.Vulkan;
using Silk.NET.Vulkan;

namespace Rendition.Gpu.Vulkan;

/// <summary>
/// The textures the layer makes, and their views. A view goes in the same table as the views adopted from outside the
/// layer, so bind groups and render passes take either. A texture rests in <see cref="ImageLayout.General"/> when only
/// compute writes it, and in <see cref="ImageLayout.ShaderReadOnlyOptimal"/> otherwise. One drawn to or written by compute
/// is moved there before it is handed out, which waits for the GPU; one only copies fill moves on the next recording,
/// ahead of its writes, so making it during play waits for nothing.
/// </summary>
internal sealed unsafe class VulkanImages(VulkanContext context, IdTable<AdoptedView> views) : IDisposable
{
    private readonly IdTable<VulkanTexture> _textures = new();

    /// <summary>The writes and first moves waiting for the next recording.</summary>
    public VulkanWrites Writes { get; } = new(context);

    /// <summary>
    /// Makes a texture. <paramref name="rests"/>, when given, is where it rests instead of where its usage says, for
    /// one whose own code moves it, and it is moved there at once.
    /// </summary>
    public TextureId Create(in TextureDescription description, ImageLayout? rests = null)
    {
        var format = VulkanFormats.Of(description.Format);
        bool volume = description.Volume;
        var info = new ImageCreateInfo
        {
            SType = StructureType.ImageCreateInfo,
            Flags = description.Cube ? ImageCreateFlags.CreateCubeCompatibleBit : ImageCreateFlags.None,
            ImageType = volume ? ImageType.Type3D : ImageType.Type2D,
            Format = format,
            Extent = new Extent3D((uint)description.Width, (uint)description.Height, volume ? (uint)description.Layers : 1),
            MipLevels = (uint)description.Mips,
            ArrayLayers = volume ? 1 : (uint)description.Layers,
            Samples = SampleCountFlags.Count1Bit,
            Tiling = ImageTiling.Optimal,
            Usage = UsageOf(description),
            SharingMode = SharingMode.Exclusive,
            InitialLayout = ImageLayout.Undefined,
        };
        var api = context.Api;
        api.CreateImage(context.Device, &info, null, out var image).Check();
        api.GetImageMemoryRequirements(context.Device, image, out var requirements);
        var target = (description.Usage & (TextureUsage.RenderTarget | TextureUsage.Storage)) != 0;
        var allocation = context.Memory.AllocateImage(requirements, MemoryPropertyFlags.DeviceLocalBit, target);
        api.BindImageMemory(context.Device, image, allocation.Memory, allocation.Offset).Check();

        var texture = new VulkanTexture(image, allocation, description, format, []) { Rests = rests };
        if (rests is not null || description.Usage.HasFlag(TextureUsage.RenderTarget) || description.Usage.HasFlag(TextureUsage.Storage))
        {
            MoveToResting(texture);
        }
        else
        {
            Writes.Place(texture);
        }

        return new TextureId(_textures.Add(texture));
    }

    /// <summary>A view of the mips and layers <paramref name="description"/> picks, the size of its first mip.</summary>
    public ViewId CreateView(TextureId id, in ViewDescription description)
    {
        var texture = _textures[id.Value];
        var made = texture.Description;
        var (mips, layers) = description.CoverIn(made);
        var info = new ImageViewCreateInfo
        {
            SType = StructureType.ImageViewCreateInfo,
            Image = texture.Image,
            ViewType = TypeOf(made, description, layers),
            Format = texture.Format,
            SubresourceRange = new ImageSubresourceRange(texture.Aspect, (uint)description.BaseMip, (uint)mips, (uint)description.BaseLayer, (uint)layers),
        };
        context.Api.CreateImageView(context.Device, &info, null, out var view).Check();
        var extent = new GpuExtent((uint)Math.Max(1, made.Width >> description.BaseMip), (uint)Math.Max(1, made.Height >> description.BaseMip));
        int viewId = views.Add(new AdoptedView(
            view, texture.Image, extent, Storage: texture.Resting == ImageLayout.General, Mip: (uint)description.BaseMip, Layer: (uint)description.BaseLayer,
            Layers: (uint)layers));
        texture.Views.Add(viewId);
        return new ViewId(viewId);
    }

    /// <summary>The kind of view <paramref name="view"/> is of a texture made as <paramref name="made"/>, covering <paramref name="layers"/> layers.</summary>
    public static ImageViewType TypeOf(in TextureDescription made, in ViewDescription view, int layers)
    {
        if (made.Volume)
        {
            return ImageViewType.Type3D;
        }

        if (view.Cube)
        {
            return layers > 6 ? ImageViewType.TypeCubeArray : ImageViewType.TypeCube;
        }

        return layers > 1 || view.Array ? ImageViewType.Type2DArray : ImageViewType.Type2D;
    }

    public VulkanTexture TextureOf(TextureId id) => _textures[id.Value];

    public void Write(TextureId id, in TextureWrite write, ReadOnlySpan<byte> bytes) => Writes.Write(_textures[id.Value], write, bytes);

    /// <summary>Destroys the texture and its views at once, dropping its waiting writes: the frames that used them must be done.</summary>
    public void Destroy(TextureId id)
    {
        var texture = _textures[id.Value];
        _textures.Remove(id.Value);
        Writes.Drop(texture);
        Destroy(texture);
    }

    public void Dispose()
    {
        Writes.Dispose();
        foreach (var texture in _textures.Items.ToList())
        {
            Destroy(texture);
        }
    }

    private void Destroy(VulkanTexture texture)
    {
        foreach (int view in texture.Views)
        {
            context.Api.DestroyImageView(context.Device, views[view].View, null);
            views.Remove(view);
        }

        context.Api.DestroyImage(context.Device, texture.Image, null);
        context.Memory.Free(texture.Allocation);
    }

    private void MoveToResting(VulkanTexture texture)
    {
        var api = context.Api;
        var made = texture.Description;
        var transition = new ImageTransition(texture.Image, texture.Aspect, ImageLayout.Undefined, texture.Resting)
        {
            MipCount = (uint)made.Mips,
            LayerCount = texture.ArrayLayers,
        };
        context.SubmitAndWait(cmd => api.Transition(cmd, transition,
            (PipelineStageFlags2.None, AccessFlags2.None), (PipelineStageFlags2.AllCommandsBit, AccessFlags2.MemoryReadBit)));
        texture.Placed = true;
    }

    private static ImageUsageFlags UsageOf(in TextureDescription description)
    {
        var usage = description.Usage;
        var flags = ImageUsageFlags.SampledBit;
        if (usage.HasFlag(TextureUsage.RenderTarget))
        {
            flags |= description.Format == GpuFormat.Depth32Float ? ImageUsageFlags.DepthStencilAttachmentBit : ImageUsageFlags.ColorAttachmentBit;
        }

        if (usage.HasFlag(TextureUsage.Storage))
        {
            flags |= ImageUsageFlags.StorageBit;
        }

        if (usage.HasFlag(TextureUsage.CopySource))
        {
            flags |= ImageUsageFlags.TransferSrcBit;
        }

        if (usage.HasFlag(TextureUsage.CopyDestination))
        {
            flags |= ImageUsageFlags.TransferDstBit;
        }

        return flags;
    }
}

/// <summary>A texture the layer made: its image, its memory, what it was made as, and the ids of its views.</summary>
internal sealed record class VulkanTexture(Image Image, GpuAllocation Allocation, TextureDescription Description, Format Format, List<int> Views)
{
    /// <summary>Whether the image has been moved from where it was made to where it rests.</summary>
    public bool Placed { get; set; }

    public ImageAspectFlags Aspect => Description.Format == GpuFormat.Depth32Float ? ImageAspectFlags.DepthBit : ImageAspectFlags.ColorBit;

    /// <summary>Where the image rests when its maker said, rather than where its usage says.</summary>
    public ImageLayout? Rests { get; init; }

    /// <summary>The image's array layers: a volume's slices are its depth, so it has one.</summary>
    public uint ArrayLayers => Description.Volume ? 1 : (uint)Description.Layers;

    /// <summary>
    /// Where the image waits between passes: where its maker said, or, for one only compute writes, where compute can
    /// write it.
    /// </summary>
    public ImageLayout Resting => Rests ?? (Description.Usage.HasFlag(TextureUsage.Storage) && (Description.Usage & (TextureUsage.RenderTarget | TextureUsage.Sampled)) == 0
        ? ImageLayout.General
        : ImageLayout.ShaderReadOnlyOptimal);
}
