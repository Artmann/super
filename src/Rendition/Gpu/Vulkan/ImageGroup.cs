using Silk.NET.Vulkan;

namespace Rendition.Gpu.Vulkan;

/// <summary>How an <see cref="ImageGroup"/> binds an image, and so the layout the image rests in between passes.</summary>
internal enum GroupImageUse
{
    /// <summary>Read through a sampler, resting where the view says: where the layer leaves it, or as it was adopted.</summary>
    Sampled,

    /// <summary>Depth read through a sampler while it is attached read-only, as glass and particles read it, in <see cref="ImageLayout.DepthReadOnlyOptimal"/>.</summary>
    Depth,

    /// <summary>An image a compute pass writes, read through a sampler while it rests in <see cref="ImageLayout.General"/>.</summary>
    Stored,

    /// <summary>
    /// Bound for a compute shader to write. The layer moves a view of a texture it made to rest elsewhere to
    /// <see cref="ImageLayout.General"/> for each dispatch; any other view rests there already, or its owner moves it.
    /// </summary>
    Written,
}

/// <summary>
/// An image for an <see cref="ImageGroup"/>: the binding name its shader gives it, the view, the sampler to read it
/// through, or the group's own when left out, and how the group binds it.
/// </summary>
internal readonly record struct GroupImage(string Name, ViewId View, SamplerId Sampler = default, GroupImageUse Use = GroupImageUse.Sampled)
{
    public static implicit operator GroupImage((string Name, ViewId View) image) => new(image.Name, image.View);
}

/// <summary>
/// A bind group of images, each bound by the name its shader gives it. Made again whenever the images change, which
/// must only happen while the GPU is idle. An image bound as depth or stored rests
/// somewhere its view doesn't say, so the group binds a view of its own of it, which says where.
/// </summary>
internal sealed class ImageGroup(VulkanGpu gpu, SamplerId sampler) : IDisposable
{
    private readonly List<ViewId> _aliases = [];

    /// <summary>The group to set, or 0 before the first <c>Make</c>.</summary>
    public BindGroupId Id { get; private set; }

    /// <summary>
    /// Lets go of the group, then makes it again for <paramref name="pipeline"/>'s group <paramref name="group"/>, also
    /// binding <paramref name="buffers"/>, which the caller keeps.
    /// </summary>
    public void Make(PipelineId pipeline, int group, ReadOnlySpan<GroupImage> images, ReadOnlySpan<(string Name, BufferId Buffer)> buffers = default)
    {
        Dispose();
        Id = gpu.CreateBindGroup(pipeline, group, Binds(images, buffers));
    }

    /// <summary>
    /// Lets go of the group, then makes it again from the shared <paramref name="layout"/>, binding every one of its
    /// entries from <paramref name="images"/> and <paramref name="buffers"/>.
    /// </summary>
    public void Make(GroupLayoutId layout, ReadOnlySpan<GroupImage> images, ReadOnlySpan<(string Name, BufferId Buffer)> buffers = default)
    {
        Dispose();
        Id = gpu.CreateBindGroup(layout, Binds(images, buffers));
    }

    private Bind[] Binds(ReadOnlySpan<GroupImage> images, ReadOnlySpan<(string Name, BufferId Buffer)> buffers)
    {
        var binds = new Bind[images.Length + buffers.Length];
        for (int i = 0; i < buffers.Length; i++)
        {
            binds[images.Length + i] = Bind.Buffer(buffers[i].Name, buffers[i].Buffer);
        }

        for (int i = 0; i < images.Length; i++)
        {
            var image = images[i];
            var view = image.Use is GroupImageUse.Sampled or GroupImageUse.Written ? image.View : Alias(image);
            binds[i] = image.Use == GroupImageUse.Written
                ? Bind.StorageImage(image.Name, view)
                : Bind.Image(image.Name, view, image.Sampler.Value == 0 ? sampler : image.Sampler);
        }

        return binds;
    }

    private ViewId Alias(in GroupImage image)
    {
        var use = image.Use;
        var alias = gpu.Bridge.Adopt(new AdoptedView(
            gpu.Bridge.HandleOf(image.View), default, default, ReadOnlyDepth: use == GroupImageUse.Depth, Storage: use == GroupImageUse.Stored));
        _aliases.Add(alias);
        return alias;
    }

    public void Dispose()
    {
        if (Id.Value == 0)
        {
            return;
        }

        gpu.Destroy(Id);
        foreach (var alias in _aliases)
        {
            gpu.Bridge.Release(alias);
        }

        _aliases.Clear();
        Id = default;
    }
}
