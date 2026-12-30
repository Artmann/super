using Silk.NET.Vulkan;
using Rendition.Vulkan;

namespace Rendition.Gpu.Vulkan;

/// <summary>
/// A texture another renderer on the same device samples, as the <see cref="GpuSurface"/> an inner renderer draws its
/// frames into. The texture rests ready to sample: each frame moves it to an attachment and back, and nothing is
/// presented. Both renderers submit on one queue from one thread, the inner one first, so the outer frame samples the
/// picture the inner frame just drew. See "An inner renderer" in docs/design/rendition.md.
/// </summary>
internal sealed unsafe class TextureSurface : GpuSurface
{
    private const PipelineStageFlags2 ColorStage = PipelineStageFlags2.ColorAttachmentOutputBit;

    private readonly VulkanContext _context;
    private readonly VulkanGpu _gpu;
    private readonly SurfaceReadback _readback;
    private readonly Func<int, int, InnerTarget> _remake;
    private Image _image;
    private ViewId _view;
    private Extent2D _extent;
    private int _frame;

    /// <summary>
    /// A surface over <paramref name="target"/>, a texture the outer renderer's layer made as a sampled render target,
    /// for frames <paramref name="gpu"/>, the inner renderer's layer, records. <paramref name="remake"/> puts a texture
    /// of another size in its place, while the GPU is idle.
    /// </summary>
    public TextureSurface(VulkanGpu gpu, in InnerTarget target, Func<int, int, InnerTarget> remake)
    {
        _gpu = gpu;
        _context = gpu.Bridge.Context;
        _readback = new SurfaceReadback(_context);
        _remake = remake;
        Take(target);
    }

    private void Take(in InnerTarget target)
    {
        _image = target.Image;
        _extent = new Extent2D((uint)target.Width, (uint)target.Height);
        _view = _gpu.Bridge.Adopt(new AdoptedView(target.View, target.Image, new GpuExtent(_extent.Width, _extent.Height), Held: true));
    }

    public override GpuFormat Format => InnerTarget.Format;

    public override int Width => (int)_extent.Width;

    public override int Height => (int)_extent.Height;

    /// <summary>Has the outer renderer make the texture again when the size is another one. Waits for the GPU then.</summary>
    public override void Configure(int width, int height, bool vsync, bool exclusive)
    {
        if (width == Width && height == Height)
        {
            return;
        }

        // Frames in flight of both renderers still use the texture being replaced: this waits for the device they share.
        _context.WaitIdle();
        var target = _remake(width, height);
        _gpu.Bridge.Release(_view);
        Take(target);
    }

    public override bool Acquire(int frame, out ViewId image)
    {
        _frame = frame;
        image = _view;
        return true;
    }

    public override void Begin(CommandList list) =>
        _context.Api.Transition(_gpu.Native(list), new ImageTransition(_image, ImageAspectFlags.ColorBit,
            ImageLayout.ShaderReadOnlyOptimal, ImageLayout.ColorAttachmentOptimal),
            (PipelineStageFlags2.FragmentShaderBit, AccessFlags2.ShaderSampledReadBit), (ColorStage, AccessFlags2.ColorAttachmentWriteBit));

    public override void End(CommandList list)
    {
        var cmd = _gpu.Native(list);
        var layout = ImageLayout.ColorAttachmentOptimal;
        var drawn = (ColorStage, AccessFlags2.ColorAttachmentWriteBit);
        if (Requested is not null)
        {
            _readback.Copy(cmd, (_image, Format), _extent, TakeRequested(_frame));
            (layout, drawn) = (ImageLayout.TransferSrcOptimal, (PipelineStageFlags2.CopyBit, AccessFlags2.None));
        }

        _context.Api.Transition(cmd, new ImageTransition(_image, ImageAspectFlags.ColorBit, layout, ImageLayout.ShaderReadOnlyOptimal),
            drawn, (PipelineStageFlags2.FragmentShaderBit, AccessFlags2.ShaderSampledReadBit));
    }

    /// <summary>Nothing is shown: the outer renderer's frame samples the texture.</summary>
    public override bool Present() => true;

    public override void Collect(int frame) => _readback.Collect(frame);

    public override void Dispose()
    {
        _readback.Dispose();
        _gpu.Bridge.Release(_view);
    }
}

/// <summary>
/// The texture an inner renderer draws into, as the outer renderer's layer made it: its image and a view of it on the
/// device both share, and its size in pixels.
/// </summary>
internal readonly record struct InnerTarget(VulkanContext Context, Image Image, ImageView View, int Width, int Height)
{
    /// <summary>The picture's format, which the interface and surfaces sample as colour.</summary>
    public const GpuFormat Format = GpuFormat.Rgba8UnormSrgb;
}
