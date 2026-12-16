using System.Numerics;
using System.Runtime.InteropServices;
using Rendition.Gpu;
using Rendition.Vulkan;

namespace Rendition.Passes;

/// <summary>
/// The faces a reflection probe's capture is drawn into, <see cref="ProbeCubes.FaceSize"/> across with their depth, and
/// the cube that finishes it: reflection_sky.comp writes the faces into the cube's sharpest level, with the sky where
/// nothing covered them, and draws halve it into a full chain of mips for the blur to read. The faces are a texture of
/// their own because WebGPU reads and writes no rgba16float storage in one shader without texture-formats-tier2. All of
/// it goes through the GPU layer, which moves the textures between the passes. See <see cref="ReflectionCapturePass"/>.
/// </summary>
internal sealed class ReflectionCaptureCube : IDisposable
{
    /// <summary>The mips of the capture, from <see cref="ProbeCubes.FaceSize"/> across down to one texel.</summary>
    public static readonly uint Mips = (uint)BitOperations.Log2(ProbeCubes.FaceSize) + 1;

    // Must match the Fill block in reflection_sky.comp.
    [StructLayout(LayoutKind.Sequential)]
    private struct SkyConstants
    {
        public float EnvironmentIntensity;
    }

    private readonly GpuDevice _gpu;
    private readonly (TextureId Drawn, TextureId Depth, TextureId Cube) _textures;
    private readonly ComputePass _fill;
    private readonly ImageGroup _group;
    private readonly MipDraws _mips;

    /// <summary>
    /// Makes the faces, the cube and the sky fill, which reads <paramref name="sky"/>, the environment's sharp cube. That
    /// stays the same image for as long as the renderer lives.
    /// </summary>
    public ReflectionCaptureCube(GpuDevice gpu, ViewId sky)
    {
        _gpu = gpu;
        int size = (int)ProbeCubes.FaceSize;
        _textures = (
            gpu.CreateTexture(new TextureDescription(size, size, GBuffer.HdrFormat, TextureUsage.RenderTarget) { Layers = 6 }),
            gpu.CreateTexture(new TextureDescription(size, size, GpuFormat.Depth32Float, TextureUsage.RenderTarget) { Layers = 6 }),
            gpu.CreateTexture(new TextureDescription(size, size, GBuffer.HdrFormat, TextureUsage.RenderTarget | TextureUsage.Storage)
            {
                Layers = 6, Mips = (int)Mips, Cube = true,
            }));
        var drawn = gpu.CreateView(_textures.Drawn, new ViewDescription(Array: true));
        var top = gpu.CreateView(_textures.Cube, new ViewDescription(Mips: 1, Array: true));
        CubeView = gpu.CreateView(_textures.Cube, new ViewDescription { Cube = true });
        Views = CubeViews.Of(gpu, (_textures.Drawn, _textures.Depth), 0);

        // The fill reads the drawn faces texel by texel, and only the sky's sharpest level.
        _fill = new ComputePass(gpu, "reflection_sky.comp");
        _group = new ImageGroup(gpu, gpu.CreateSampler(new SamplerDescription(SamplerFilter.Linear)));
        _group.Make(_fill.Pipeline, 0, [("sky", sky), ("drawn", drawn), new GroupImage("capture", top, Use: GroupImageUse.Written)]);
        var extent = new GpuExtent(ProbeCubes.FaceSize, ProbeCubes.FaceSize);
        _mips = new MipDraws(gpu, new MipImage(GBuffer.HdrFormat, extent, Mips, 6, _textures.Cube));
    }

    /// <summary>The faces and depth as the capture draws into them.</summary>
    public CubeViews Views { get; }

    /// <summary>The capture with all its mips, for the blur to read.</summary>
    public ViewId CubeView { get; }

    /// <summary>
    /// After the faces are drawn, writes them into the cube's sharpest level, with the sky at the view's environment
    /// intensity where nothing covered them, then makes the mips, leaving them all ready to sample.
    /// </summary>
    public void RecordFinish(CommandList list, float environmentIntensity)
    {
        var constants = new SkyConstants { EnvironmentIntensity = environmentIntensity };
        int groups = (int)(ProbeCubes.FaceSize + 7) / 8;
        _fill.Record(list, [_group.Id], MemoryMarshal.AsBytes(new ReadOnlySpan<SkyConstants>(in constants)), (groups, groups, 6));
        _mips.Record(list);
    }

    /// <summary>Destroys the faces, their depth, the cube and every view of them.</summary>
    public void Dispose()
    {
        _mips.Dispose();
        _group.Dispose();
        _fill.Dispose();
        _gpu.Destroy(_textures.Drawn);
        _gpu.Destroy(_textures.Depth);
        _gpu.Destroy(_textures.Cube);
    }
}
