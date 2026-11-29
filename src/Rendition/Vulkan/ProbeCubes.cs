using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Rendition.Passes;

namespace Rendition.Vulkan;

/// <summary>
/// The reflection probes' cube map array, RGBA16F with one mip per roughness step, made by the GPU layer. It starts with
/// room for <see cref="FirstCapacity"/> probes and doubles when asked to, up to
/// <see cref="ReflectionProbeOrder.MaxProbes"/>, keeping every cube in its place. It rests ready to sample, and the blur
/// moves a level to General while it writes it.
/// </summary>
internal sealed class ProbeCubes : IDisposable
{
    public const uint FaceSize = 128;

    /// <summary>How many probes the array holds before it first grows.</summary>
    public const int FirstCapacity = 8;

    /// <summary>Same roughness steps as the studio. See REFLECTION_LODS in Shaders/brdf.glsl.</summary>
    public const int Mips = 6;

    private readonly VulkanContext _context;
    private readonly VulkanGpu _gpu;
    private readonly ViewId[] _levels = new ViewId[ReflectionProbeOrder.MaxProbes * Mips];
    private TextureId _texture;

    /// <summary>Every cube, for sampling. A new view each time the array grows.</summary>
    public ViewId View { get; private set; }

    /// <summary>How many cubes the array holds.</summary>
    public int Capacity { get; private set; }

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
    public ViewId Level(int cube, int mip) => _levels[cube * Mips + mip];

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
        _gpu.RecordLikeAFrame(_context, list => RecordCopy(list, _texture, texture));

        _gpu.Destroy(_texture);
        _texture = texture;
        Capacity = capacity;
        CreateViews();
    }

    public void Dispose() => _gpu.Destroy(_texture);

    // Copies every mip of the old cubes into the front of the new array. The layer moves both for the copy and back to rest.
    private void RecordCopy(CommandList list, TextureId old, TextureId texture)
    {
        int layers = Capacity * 6;
        for (int mip = 0; mip < Mips; mip++)
        {
            int size = (int)FaceSize >> mip;
            list.Copy(new TextureCopy(old, mip, 0, 0, size, size, 0, layers), new TextureCopy(texture, mip, 0, 0, size, size, 0, layers));
        }
    }

    // The blur writes a level as storage, but the cubes rest sampled, as the lighting reads them.
    private TextureId CreateTexture(int capacity) => _gpu.CreateTexture(
        new TextureDescription((int)FaceSize, (int)FaceSize, GpuFormat.Rgba16Float,
            TextureUsage.Storage | TextureUsage.Sampled | TextureUsage.CopySource | TextureUsage.CopyDestination) { Layers = capacity * 6, Mips = Mips, Cube = true });

    private void CreateViews()
    {
        View = _gpu.CreateView(_texture, new ViewDescription { Cube = true });
        for (int cube = 0; cube < Capacity; cube++)
        {
            for (int mip = 0; mip < Mips; mip++)
            {
                _levels[cube * Mips + mip] = _gpu.CreateView(_texture, new ViewDescription(BaseMip: mip, Mips: 1, BaseLayer: cube * 6, Layers: 6));
            }
        }
    }
}
