namespace Rendition.Gpu;

/// <summary>How a bound image is read, which a backend that tracks where images rest, as Vulkan does, needs to know.</summary>
internal enum ImageRead
{
    /// <summary>Sampled where it rests after the pass that made it, as most images are.</summary>
    Sampled,

    /// <summary>Depth sampled while it is attached read-only, as glass and particles read it.</summary>
    AttachedDepth,

    /// <summary>An image compute shaders write, sampled while it rests for them between passes.</summary>
    Stored,
}

/// <summary>One resource for a bind group, given by the name the shader calls it.</summary>
internal readonly struct Bind
{
    private Bind(string name, ViewId view, SamplerId sampler, BufferId buffer, ImageRead read = ImageRead.Sampled)
    {
        Name = name;
        View = view;
        Sampler = sampler;
        BufferId = buffer;
        Read = read;
    }

    public string Name { get; }

    public ViewId View { get; }

    public SamplerId Sampler { get; }

    /// <summary>The buffer, for a uniform or storage buffer binding; 0 for an image.</summary>
    public BufferId BufferId { get; }

    /// <summary>How the image is read, for an image read through a sampler.</summary>
    public ImageRead Read { get; }

    /// <summary>An image read through a sampler, which GLSL declares as a <c>sampler2D</c> and its kin.</summary>
    public static Bind Image(string name, ViewId view, SamplerId sampler, ImageRead read = ImageRead.Sampled) =>
        new(name, view, sampler, default, read);

    /// <summary>An image a compute shader writes or reads texel by texel, which GLSL declares as an <c>image2D</c> and its kin.</summary>
    public static Bind StorageImage(string name, ViewId view) => new(name, view, default, default);

    /// <summary>
    /// A whole uniform or storage buffer, named as GLSL names its instance, such as <c>lights</c> in
    /// <c>buffer Lights { … } lights;</c>, or by its block, <c>Lights</c>, when it has no instance name.
    /// </summary>
    public static Bind Buffer(string name, BufferId buffer) => new(name, default, default, buffer);
}
