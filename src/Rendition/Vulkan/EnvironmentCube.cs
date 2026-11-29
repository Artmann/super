using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Silk.NET.Vulkan;

namespace Rendition.Vulkan;

/// <summary>
/// An Rgba16f cube map for the environment, made by the GPU layer: a view that samples all its mips, one storage view
/// per mip for compute shaders to write, and the layout change between writing a level and sampling it. Its lower mips
/// can be drawn too, halved from the ones above by <see cref="Passes.MipDraws"/>. It rests ready to sample.
/// </summary>
internal sealed class EnvironmentCube : IDisposable
{
    private readonly VulkanContext _context;
    private readonly VulkanGpu _gpu;
    private readonly TextureId _texture;
    private readonly ImageView[] _mips;

    public Image Image { get; }
    public uint Size { get; }
    public uint MipCount { get; }

    /// <summary>A cube view over every mip, for sampling.</summary>
    public ImageView Sampled { get; }

    public EnvironmentCube(VulkanContext context, VulkanGpu gpu, uint size, uint mipCount)
    {
        _context = context;
        _gpu = gpu;
        Size = size;
        MipCount = mipCount;
        _texture = gpu.CreateTexture(new TextureDescription((int)size, (int)size, GpuFormat.Rgba16Float,
            TextureUsage.RenderTarget | TextureUsage.Storage | TextureUsage.CopySource) { Layers = 6, Mips = (int)mipCount, Cube = true });
        Image = gpu.Bridge.ImageOf(_texture);
        Sampled = CreateView(mipCount);
        _mips = new ImageView[mipCount];
        for (int mip = 0; mip < mipCount; mip++)
        {
            _mips[mip] = gpu.Bridge.HandleOf(gpu.CreateView(_texture, new ViewDescription(BaseMip: mip, Mips: 1, Array: true)));
        }
    }

    /// <summary>A view of one mip's six faces as an array, for a compute shader to write.</summary>
    public ImageView Storage(int mip) => _mips[mip];

    public CubeLevel Level(int mip) => new(Image, mip, Size >> mip, _texture);

    /// <summary>A cube view of the first <paramref name="mipCount"/> mips, which goes with the cube.</summary>
    public ImageView CreateView(uint mipCount) => _gpu.Bridge.HandleOf(_gpu.CreateView(_texture, new ViewDescription(Mips: (int)mipCount) { Cube = true }));

    /// <summary>Takes a level a compute shader just wrote from General to ready for any shader to sample.</summary>
    public void Ready(CommandBuffer cmd, int mip) =>
        _context.Api.Transition(cmd,
            new ImageTransition(Image, ImageAspectFlags.ColorBit, ImageLayout.General, ImageLayout.ShaderReadOnlyOptimal) { BaseMip = (uint)mip, LayerCount = 6 },
            (PipelineStageFlags2.ComputeShaderBit, AccessFlags2.ShaderStorageWriteBit),
            (PipelineStageFlags2.AllCommandsBit, AccessFlags2.ShaderSampledReadBit));

    /// <summary>Destroys the cube and every view of it.</summary>
    public void Dispose() => _gpu.Destroy(_texture);
}
