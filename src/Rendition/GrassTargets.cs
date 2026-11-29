using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// The grass's buffers and its ground map, made the first frame with grass and pointed at by every frame slot's set:
/// the uniforms and squares each slot writes, and the blades, the indirect draw's arguments and the map they share.
/// The GPU layer makes all of them, and each slot's bind group of them.
/// </summary>
internal sealed unsafe class GrassTargets : IDisposable
{
    /// <summary>The format of the ground map's info: how thick the grass stands, and the draw's look.</summary>
    public const GpuFormat InfoFormat = GpuFormat.Rgba8Unorm;

    // One scattered blade, as Shaders/grass.glsl lays out its Blade.
    private const int BladeSize = 48;

    private readonly VulkanGpu _gpu;
    private readonly CpuBuffer[] _uniforms = new CpuBuffer[FrameRing.Count];
    private readonly CpuBuffer[] _tiles = new CpuBuffer[FrameRing.Count];
    private readonly BufferId _blades;
    private readonly RenderTarget _height;
    private readonly RenderTarget _info;
    private readonly BindGroupId[] _groups = new BindGroupId[FrameRing.Count];

    public GrassTargets(VulkanGpu gpu, GroupLayoutId layout, SamplerId nearest)
    {
        _gpu = gpu;
        for (int i = 0; i < FrameRing.Count; i++)
        {
            _uniforms[i] = CpuBuffer.Create(_gpu, sizeof(GrassUniforms), BufferUsage.Uniform);
            _tiles[i] = CpuBuffer.Create(_gpu, (long)GrassField.MaxTiles * sizeof(GrassTile), BufferUsage.Storage);
        }

        _blades = _gpu.CreateBuffer(new BufferDescription(
            (long)GrassField.DetailStart(GrassField.Details) * BladeSize, BufferUsage.Storage));
        Args = _gpu.CreateBuffer(new BufferDescription(
            GrassStage.ArgsSize, BufferUsage.Storage | BufferUsage.Indirect | BufferUsage.CopyDestination));
        ArgsStart = CreateArgsStart(_gpu);

        var extent = new GpuExtent(GrassField.CaptureSize, GrassField.CaptureSize);
        _height = new RenderTarget(_gpu, GBuffer.DepthFormat, extent, TextureUsage.RenderTarget);
        _info = new RenderTarget(_gpu, InfoFormat, extent, TextureUsage.RenderTarget);
        for (int i = 0; i < FrameRing.Count; i++)
        {
            _groups[i] = MakeGroup(layout, nearest, i);
        }
    }

    /// <summary>Each detail's indirect draw's arguments, which the scatter counts the blades into.</summary>
    public BufferId Args { get; }

    /// <summary>The arguments each frame starts from, copied over <see cref="Args"/>: each detail's vertices and no blades.</summary>
    public BufferId ArgsStart { get; }

    /// <summary>The ground map's heights, as depth: 0 where there is no ground.</summary>
    public ViewId Height => _height.Id;

    /// <summary>The ground map's info.</summary>
    public ViewId Info => _info.Id;

    /// <summary>The uniforms <paramref name="slot"/> writes.</summary>
    public CpuBuffer Uniforms(int slot) => _uniforms[slot];

    /// <summary>The squares <paramref name="slot"/> writes.</summary>
    public CpuBuffer Tiles(int slot) => _tiles[slot];

    /// <summary>The grass's bind group for <paramref name="slot"/>: its uniforms and squares, and the shared blades, arguments and map.</summary>
    public BindGroupId Group(int slot) => _groups[slot];

    // WebGPU can't write a buffer from inside an encoder, so each frame copies the arguments from this one.
    private static BufferId CreateArgsStart(VulkanGpu gpu)
    {
        var start = gpu.CreateBuffer(new BufferDescription(
            GrassStage.ArgsSize, BufferUsage.CopySource | BufferUsage.CopyDestination));
        var words = new uint[GrassField.Details * 4];
        for (int i = 0; i < GrassField.Details; i++)
        {
            words[4 * i] = (uint)GrassField.DetailVertices[i];
        }

        gpu.WriteBuffer(start, 0, System.Runtime.InteropServices.MemoryMarshal.AsBytes(words.AsSpan()));
        return start;
    }

    // As GrassPipelines lays the group out.
    private BindGroupId MakeGroup(GroupLayoutId layout, SamplerId nearest, int slot) => _gpu.CreateBindGroup(layout,
    [
        Bind.Buffer("GrassField", _uniforms[slot].Id),
        Bind.Buffer("GrassTiles", _tiles[slot].Id),
        Bind.Buffer("GrassBlades", _blades),
        Bind.Buffer("args", Args),
        Bind.Image("groundHeight", Height, nearest),
        Bind.Image("groundInfo", Info, nearest),
    ]);

    public void Dispose()
    {
        foreach (var group in _groups)
        {
            _gpu.Destroy(group);
        }

        foreach (var buffer in _uniforms)
        {
            buffer.Dispose();
        }

        foreach (var buffer in _tiles)
        {
            buffer.Dispose();
        }

        _gpu.Destroy(Args);
        _gpu.Destroy(ArgsStart);
        _gpu.Destroy(_blades);
        _height.Dispose();
        _info.Dispose();
    }
}
