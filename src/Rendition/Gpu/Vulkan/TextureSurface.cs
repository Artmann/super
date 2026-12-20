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
    private readonly Image _image;
    private readonly ViewId _view;
    private readonly Extent2D _extent;
    private int _frame;

    /// <summary>
    /// A surface over <paramref name="target"/>, a texture the outer renderer's layer made as a sampled render target,
    /// for frames <paramref name="gpu"/>, the inner renderer's layer, records.
    /// </summary>
    public TextureSurface(VulkanGpu gpu, in InnerTarget target)
    {
        _gpu = gpu;
        _context = gpu.Bridge.Context;
        _readback = new SurfaceReadback(_context);
        _image = target.Image;
        _extent = new Extent2D((uint)target.Width, (uint)target.Height);
        _view = gpu.Bridge.Adopt(new AdoptedView(target.View, target.Image, new GpuExtent(_extent.Width, _extent.Height), Held: true));
    }

    public override GpuFormat Format => InnerTarget.Format;

    public override int Width => (int)_extent.Width;

    public override int Height => (int)_extent.Height;

    /// <summary>The texture keeps its size, so there is nothing to make again.</summary>
    public override void Configure(int width, int height, bool vsync, bool exclusive)
    {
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
