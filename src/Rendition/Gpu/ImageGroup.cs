namespace Rendition.Gpu;

/// <summary>How an <see cref="ImageGroup"/> binds an image.</summary>
internal enum GroupImageUse
{
    /// <summary>Read through a sampler, where the pass that made it left it.</summary>
    Sampled,

    /// <summary>Depth read through a sampler while it is attached read-only, as glass and particles read it.</summary>
    Depth,

    /// <summary>An image a compute pass writes, read through a sampler while it rests for compute between passes.</summary>
    Stored,

    /// <summary>
    /// Bound for a compute shader to write. On Vulkan the layer moves a view of a texture it made to rest elsewhere to
    /// General for each dispatch; any other view rests there already, or its owner moves it.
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
/// must only happen while the GPU is idle.
/// </summary>
internal sealed class ImageGroup(GpuDevice gpu, SamplerId sampler) : IDisposable
{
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

    /// <summary>The binds <c>Make</c> makes the group from, for a caller that adds its own.</summary>
    public Bind[] Binds(ReadOnlySpan<GroupImage> images, ReadOnlySpan<(string Name, BufferId Buffer)> buffers = default)
    {
        var binds = new Bind[images.Length + buffers.Length];
        for (int i = 0; i < buffers.Length; i++)
        {
            binds[images.Length + i] = Bind.Buffer(buffers[i].Name, buffers[i].Buffer);
        }

        for (int i = 0; i < images.Length; i++)
        {
            var image = images[i];
            binds[i] = image.Use == GroupImageUse.Written
                ? Bind.StorageImage(image.Name, image.View)
                : Bind.Image(image.Name, image.View, image.Sampler.Value == 0 ? sampler : image.Sampler, ReadOf(image.Use));
        }

        return binds;
    }

    private static ImageRead ReadOf(GroupImageUse use) => use switch
    {
        GroupImageUse.Depth => ImageRead.AttachedDepth,
        GroupImageUse.Stored => ImageRead.Stored,
        _ => ImageRead.Sampled,
    };

    public void Dispose()
    {
        if (Id.Value == 0)
        {
            return;
        }

        gpu.Destroy(Id);
        Id = default;
    }
}
