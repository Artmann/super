using Rendition.Gpu;
using Rendition.Gpu.Vulkan;

namespace Rendition.Vulkan;

/// <summary>
/// A texture of the GPU layer a pass draws into and a later pass samples from, with a view of all of it and one of
/// each layer. It rests ready to be sampled, and the layer moves it to drawing and back. The bakers make theirs
/// outside the layer, as <see cref="RawTarget"/>s.
/// </summary>
internal sealed class RenderTarget : IDisposable
{
    /// <summary>The layer that made the target.</summary>
    public readonly VulkanGpu Gpu;

    /// <summary>The view of every layer and mip.</summary>
    public readonly ViewId Id;

    /// <summary>The view of each layer's first mip.</summary>
    public readonly ViewId[] LayerIds;

    public readonly GpuFormat Format;

    /// <summary>The size of the first mip.</summary>
    public readonly GpuExtent Extent;

    /// <summary>How many mip levels the texture has. <see cref="Id"/> covers them all.</summary>
    public readonly uint Mips;

    /// <summary>The layer's texture, for copies on the layer.</summary>
    public readonly TextureId Texture;

    /// <summary>Makes the target, ready to be sampled. A <paramref name="cube"/> one can be viewed as cubes too.</summary>
    public RenderTarget(VulkanGpu gpu, GpuFormat format, GpuExtent extent, TextureUsage usage, uint layers = 1, uint mips = 1, bool cube = false)
    {
        Gpu = gpu;
        Format = format;
        Extent = extent;
        Mips = mips;
        Texture = gpu.CreateTexture(new TextureDescription((int)extent.Width, (int)extent.Height, format, usage)
        {
            Layers = (int)layers,
            Mips = (int)mips,
            Cube = cube,
        });
        Id = gpu.CreateView(Texture, default);
        LayerIds = new ViewId[layers];
        for (int layer = 0; layer < layers; layer++)
        {
            LayerIds[layer] = gpu.CreateView(Texture, new ViewDescription(Mips: 1, BaseLayer: layer, Layers: 1));
        }
    }

    /// <summary>Destroys the texture and its views.</summary>
    public void Dispose() => Gpu.Destroy(Texture);
}
