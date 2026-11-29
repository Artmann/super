using Rendition.Gpu;
using Rendition.Gpu.Vulkan;

namespace Rendition.Vulkan;

/// <summary>
/// An Rgba16f cube map for the environment, made by the GPU layer: a view that samples all its mips, one storage view
/// per mip for compute shaders to write, which the layer moves to General for each dispatch. Its lower mips
/// can be drawn too, halved from the ones above by <see cref="Passes.MipDraws"/>. It rests ready to sample.
/// </summary>
internal sealed class EnvironmentCube : IDisposable
{
    private readonly VulkanGpu _gpu;
    private readonly TextureId _texture;
    private readonly ViewId[] _mips;

    public uint Size { get; }
    public uint MipCount { get; }

    /// <summary>A cube view over every mip, for sampling.</summary>
    public ViewId Sampled { get; }

    public EnvironmentCube(VulkanGpu gpu, uint size, uint mipCount)
    {
        _gpu = gpu;
        Size = size;
        MipCount = mipCount;
        _texture = gpu.CreateTexture(new TextureDescription((int)size, (int)size, GpuFormat.Rgba16Float,
            TextureUsage.RenderTarget | TextureUsage.Storage | TextureUsage.CopySource) { Layers = 6, Mips = (int)mipCount, Cube = true });
        Sampled = CreateView(mipCount);
        _mips = new ViewId[mipCount];
        for (int mip = 0; mip < mipCount; mip++)
        {
            _mips[mip] = gpu.CreateView(_texture, new ViewDescription(BaseMip: mip, Mips: 1, Array: true));
        }
    }

    /// <summary>The whole cube, for <see cref="Passes.MipDraws"/> to halve each mip from the one above.</summary>
    public Passes.MipImage Mips => new(default, GpuFormat.Rgba16Float, new GpuExtent(Size, Size), MipCount, 6, _texture);

    /// <summary>A view of one mip's six faces as an array, for a compute shader to write.</summary>
    public ViewId Storage(int mip) => _mips[mip];

    public CubeLevel Level(int mip) => new(mip, Size >> mip, _texture);

    /// <summary>A cube view of the first <paramref name="mipCount"/> mips, which goes with the cube.</summary>
    public ViewId CreateView(uint mipCount) => _gpu.CreateView(_texture, new ViewDescription(Mips: (int)mipCount) { Cube = true });

    /// <summary>Destroys the cube and every view of it.</summary>
    public void Dispose() => _gpu.Destroy(_texture);
}
