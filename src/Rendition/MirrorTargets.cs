using Silk.NET.Vulkan;
using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Rendition.Passes;
using Rendition.Vulkan;
using static Rendition.PassStages;

namespace Rendition;

/// <summary>
/// The planar reflection's picture: two layers of one HDR array, the lit colour and how high each surface stands over
/// the plane, with up to <see cref="MaxMips"/> mips, and a depth buffer. See <see cref="PlanarStage"/>.
/// </summary>
internal sealed unsafe class MirrorTargets : IDisposable
{
    /// <summary>How many mips at most the picture is halved into: enough blur for a rough puddle.</summary>
    public const uint MaxMips = 7;

    private const uint Layers = 2;

    private readonly VulkanContext _context;
    private readonly VulkanGpu _gpu;
    private readonly RenderTarget _color;
    private readonly RenderTarget _depth;

    // What halves both layers into their mips.
    private readonly MipDraws _mips;

    // Whether the picture has been laid out for sampling since it was made.
    private bool _laidOut;

    /// <summary>Makes both layers with their mips, and the depth, at this extent, not laid out yet.</summary>
    public MirrorTargets((VulkanContext Context, VulkanGpu Gpu) device, GpuExtent extent)
    {
        var context = device.Context;
        _context = context;
        _gpu = device.Gpu;
        Extent = extent;
        uint mips = Math.Min(MaxMips, (uint)Math.Log2(Math.Max(extent.Width, extent.Height)) + 1);
        _color = new RenderTarget(context, GBuffer.HdrFormat, extent,
            ImageUsageFlags.ColorAttachmentBit, ImageAspectFlags.ColorBit,
            layers: Layers, mips: mips);
        Id = _gpu.Bridge.Adopt(_color.View);
        _depth = new RenderTarget(context, GBuffer.DepthFormat, extent, ImageUsageFlags.DepthStencilAttachmentBit, ImageAspectFlags.DepthBit);
        _mips = new MipDraws(device.Gpu, context, new MipImage(_color.Image, GpuFormat.Rgba16Float, extent, mips, Layers));
    }

    public GpuExtent Extent { get; }

    /// <summary>Both layers with their mips, as the lighting pass samples them, adopted into the layer.</summary>
    public ViewId Id { get; }

    /// <summary>The picture's mip count.</summary>
    public uint Mips => _color.Mips;

    /// <summary>Lays the picture out for sampling, once, for a frame that draws nothing into it.</summary>
    public void LayOutUnused(CommandList list)
    {
        if (_laidOut)
        {
            return;
        }

        _context.Api.Transition(_gpu.Native(list), new ImageTransition(_color.Image, ImageAspectFlags.ColorBit, ImageLayout.Undefined,
            ImageLayout.ShaderReadOnlyOptimal) { MipCount = _color.Mips, LayerCount = Layers },
            (SampledStage, SampledAccess), (SampledStage, SampledAccess));
        _laidOut = true;
    }

    /// <summary>The picture, whose two layers <see cref="MirrorPipeline"/> draws into through their own views.</summary>
    public RenderTarget Color => _color;

    /// <summary>The depth the mirror tests against while it draws.</summary>
    public RenderTarget Depth => _depth;

    /// <summary>
    /// Moves both layers' first mip and the depth to drawing. They stay with this class rather than the GPU layer,
    /// because two views of one image are drawn at once and the picture goes on to be halved into its mips.
    /// </summary>
    public void Ready(CommandList list)
    {
        var (api, cmd) = (_context.Api, _gpu.Native(list));
        api.Transition(cmd, new ImageTransition(_color.Image, ImageAspectFlags.ColorBit, ImageLayout.Undefined,
            ImageLayout.ColorAttachmentOptimal) { LayerCount = Layers }, (SampledStage, SampledAccess), (ColorStage, ColorWrite));
        api.Transition(cmd, new ImageTransition(_depth.Image, ImageAspectFlags.DepthBit, ImageLayout.Undefined,
            ImageLayout.DepthAttachmentOptimal), (DepthStages, DepthWrite), (DepthStages, DepthWrite | AccessFlags2.DepthStencilAttachmentReadBit));
    }

    /// <summary>Halves both layers down their mips once drawing has ended, leaving the picture ready to sample.</summary>
    public void Finish(CommandList list)
    {
        // The first mip goes to resting, as the GPU layer expects, so the draws can halve it.
        _context.Api.Transition(_gpu.Native(list), new ImageTransition(_color.Image, ImageAspectFlags.ColorBit, ImageLayout.ColorAttachmentOptimal,
            ImageLayout.ShaderReadOnlyOptimal) { LayerCount = Layers }, (ColorStage, ColorWrite), (SampledStage, SampledAccess));
        _mips.Record(list);
        _laidOut = true;
    }

    public void Dispose()
    {
        _mips.Dispose();
        _gpu.Bridge.Release(Id);
        _color.Dispose();
        _depth.Dispose();
    }
}
