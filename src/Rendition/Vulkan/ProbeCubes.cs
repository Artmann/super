using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Rendition.Passes;
using Silk.NET.Vulkan;

namespace Rendition.Vulkan;

/// <summary>
/// The reflection probes' cube map array, RGBA16F with one mip per roughness step, made by the GPU layer. It starts with
/// room for <see cref="FirstCapacity"/> probes and doubles when asked to, up to
/// <see cref="ReflectionProbeOrder.MaxProbes"/>, keeping every cube in its place. It rests ready to sample, and the blur
/// moves a level to General while it writes it.
/// </summary>
internal sealed unsafe class ProbeCubes : IDisposable
{
    public const uint FaceSize = 128;

    /// <summary>How many probes the array holds before it first grows.</summary>
    public const int FirstCapacity = 8;

    /// <summary>Same roughness steps as the studio. See REFLECTION_LODS in Shaders/brdf.glsl.</summary>
    public const int Mips = 6;

    private readonly VulkanContext _context;
    private readonly VulkanGpu _gpu;
    private readonly ImageView[] _levels = new ImageView[ReflectionProbeOrder.MaxProbes * Mips];
    private TextureId _texture;

    /// <summary>Every cube, for sampling. A new view each time the array grows.</summary>
    public ImageView View { get; private set; }

    /// <summary>How many cubes the array holds.</summary>
    public int Capacity { get; private set; }

    public Image Image { get; private set; }

    /// <summary>Makes the array, every cube ready to sample from the start, captured or not.</summary>
    public ProbeCubes(VulkanContext context, VulkanGpu gpu)
    {
        _context = context;
        _gpu = gpu;
        Capacity = FirstCapacity;
        _texture = CreateTexture(Capacity);
        CreateViews();
    }

    /// <summary>One cube's mip as six layers, for the blur to write.</summary>
    public ImageView Level(int cube, int mip) => _levels[cube * Mips + mip];

    /// <summary>
    /// Doubles the array, copying every cube across, so each probe keeps its place. The frames in flight
    /// still read the old array, so this waits for the GPU first, and the caller points them at
    /// <see cref="View"/> after.
    /// </summary>
    public void Grow()
    {
        _context.WaitIdle();

        int capacity = Math.Min(Capacity * 2, ReflectionProbeOrder.MaxProbes);
        var texture = CreateTexture(capacity);
        var (old, image) = (Image, _gpu.Bridge.ImageOf(texture));
        uint oldLayers = (uint)Capacity * 6;
        _context.SubmitAndWait(cmd => RecordCopy(cmd, old, image, oldLayers, (uint)capacity * 6));

        _gpu.Destroy(_texture);
        _texture = texture;
        Capacity = capacity;
        CreateViews();
    }

    public void Dispose() => _gpu.Destroy(_texture);

    // Copies every mip of the old cubes into the front of the new array, and leaves the whole new array ready to sample.
    private void RecordCopy(CommandBuffer cmd, Image old, Image image, uint oldLayers, uint layers)
    {
        var api = _context.Api;
        api.Transition(cmd, new ImageTransition(old, ImageAspectFlags.ColorBit,
            ImageLayout.ShaderReadOnlyOptimal, ImageLayout.TransferSrcOptimal) { MipCount = Mips, LayerCount = oldLayers },
            (PipelineStageFlags2.FragmentShaderBit, AccessFlags2.ShaderSampledReadBit),
            (PipelineStageFlags2.CopyBit, AccessFlags2.TransferReadBit));
        api.Transition(cmd, new ImageTransition(image, ImageAspectFlags.ColorBit,
            ImageLayout.Undefined, ImageLayout.TransferDstOptimal) { MipCount = Mips, LayerCount = layers },
            (PipelineStageFlags2.None, AccessFlags2.None),
            (PipelineStageFlags2.CopyBit, AccessFlags2.TransferWriteBit));

        var regions = stackalloc ImageCopy[Mips];
        for (int mip = 0; mip < Mips; mip++)
        {
            uint size = FaceSize >> mip;
            regions[mip] = new ImageCopy
            {
                SrcSubresource = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, (uint)mip, 0, oldLayers),
                DstSubresource = new ImageSubresourceLayers(ImageAspectFlags.ColorBit, (uint)mip, 0, oldLayers),
                Extent = new Extent3D(size, size, 1),
            };
        }

        api.CmdCopyImage(cmd, old, ImageLayout.TransferSrcOptimal, image, ImageLayout.TransferDstOptimal, Mips, regions);
        api.Transition(cmd, new ImageTransition(image, ImageAspectFlags.ColorBit,
            ImageLayout.TransferDstOptimal, ImageLayout.ShaderReadOnlyOptimal) { MipCount = Mips, LayerCount = layers },
            (PipelineStageFlags2.CopyBit, AccessFlags2.TransferWriteBit),
            (PipelineStageFlags2.FragmentShaderBit, AccessFlags2.ShaderSampledReadBit));
    }

    // The blur writes a level as storage, but the cubes rest sampled, as the lighting reads them.
    private TextureId CreateTexture(int capacity) => _gpu.Bridge.CreateTexture(
        new TextureDescription((int)FaceSize, (int)FaceSize, GpuFormat.Rgba16Float,
            TextureUsage.Storage | TextureUsage.CopySource | TextureUsage.CopyDestination) { Layers = capacity * 6, Mips = Mips, Cube = true },
        ImageLayout.ShaderReadOnlyOptimal);

    private void CreateViews()
    {
        var bridge = _gpu.Bridge;
        Image = bridge.ImageOf(_texture);
        View = bridge.HandleOf(_gpu.CreateView(_texture, new ViewDescription { Cube = true }));
        for (int cube = 0; cube < Capacity; cube++)
        {
            for (int mip = 0; mip < Mips; mip++)
            {
                _levels[cube * Mips + mip] = bridge.HandleOf(_gpu.CreateView(_texture, new ViewDescription(BaseMip: mip, Mips: 1, BaseLayer: cube * 6, Layers: 6)));
            }
        }
    }
}
