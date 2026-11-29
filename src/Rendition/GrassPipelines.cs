using System.Runtime.InteropServices;
using Silk.NET.Vulkan;
using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// The grass's pipelines and the layouts and sets they share: the scatter, the ground map's draw, and the blades'
/// draws into the G-buffer and the shadow maps, all handed to the GPU layer. See "Grass" in docs/design.md.
/// </summary>
internal sealed unsafe class GrassPipelines : IDisposable
{
    private const ShaderStageFlags Pushed = ShaderStageFlags.VertexBit | ShaderStageFlags.FragmentBit;

    // Reversed-Z, written: what every grass draw tests against.
    private static readonly DepthState Depth = new(GpuFormat.Depth32Float, CompareFunction.Greater, Write: true);

    private readonly VulkanContext _context;
    private readonly VulkanGpu _gpu;
    private readonly DescriptorSetLayout _setLayout;
    private readonly DescriptorPool _pool;
    private readonly BindGroupId _resources;
    private readonly BindGroupId[] _slots = new BindGroupId[FrameRing.Count];

    public GrassPipelines(VulkanContext context, SceneStores stores)
    {
        _context = context;
        _gpu = stores.Gpu;
        const ShaderStageFlags compute = ShaderStageFlags.ComputeBit;
        _setLayout = context.CreateSetLayout(
        [
            new(0, DescriptorType.UniformBuffer, 1, Pushed | compute),
            new(1, DescriptorType.StorageBuffer, 1, compute),
            new(2, DescriptorType.StorageBuffer, 1, compute | ShaderStageFlags.VertexBit),
            new(3, DescriptorType.StorageBuffer, 1, compute),
            new(4, DescriptorType.CombinedImageSampler, 1, compute),
            new(5, DescriptorType.CombinedImageSampler, 1, compute),
        ]);
        _pool = context.CreateDescriptorPool(
            FrameRing.Count,
            new DescriptorPoolSize(DescriptorType.UniformBuffer, FrameRing.Count),
            new DescriptorPoolSize(DescriptorType.StorageBuffer, 3 * FrameRing.Count),
            new DescriptorPoolSize(DescriptorType.CombinedImageSampler, 2 * FrameRing.Count));
        context.AllocateSets(_pool, _setLayout, Sets);
        GroupLayoutId[] groups = [stores.Kit.FrameGroup, _gpu.Bridge.Adopt(stores.Resources.Layout), _gpu.Bridge.Adopt(_setLayout)];
        _resources = _gpu.Bridge.Adopt(stores.Resources.Set);
        for (int i = 0; i < FrameRing.Count; i++)
        {
            _slots[i] = _gpu.Bridge.Adopt(Sets[i]);
        }

        Scatter = new ComputePass(_gpu, "grass_scatter.comp", groups);
        Ground = CreateGround(groups);
        Blades = CreateBlades(groups);

        // Both faces of a blade cast, and only its depth is drawn.
        Shadow = Create(new RenderPipelineDescription { VertexShader = _gpu.CreateShader("grass_shadow.vert"), Targets = [], Depth = Depth }, groups);
    }

    /// <summary>Each frame slot's set of the grass's own buffers and maps.</summary>
    public DescriptorSet[] Sets { get; } = new DescriptorSet[FrameRing.Count];

    /// <summary>Scatters blades over the planned squares.</summary>
    public ComputePass Scatter { get; }

    /// <summary>Draws the grounds' tops into the ground map.</summary>
    public PipelineId Ground { get; }

    /// <summary>Draws the blades into the G-buffer.</summary>
    public PipelineId Blades { get; }

    /// <summary>Draws the blades into a cascade of the sun's map.</summary>
    public PipelineId Shadow { get; }

    /// <summary>
    /// Fills <paramref name="groups"/> with what every grass pipeline reads: the frame's set, the resource table and
    /// the grass's set for <paramref name="slot"/>, in that order.
    /// </summary>
    public void Groups(Span<BindGroupId> groups, DescriptorSet frameSet, int slot)
    {
        groups[0] = _gpu.Bridge.Adopt(frameSet);
        groups[1] = _resources;
        groups[2] = _slots[slot];
    }

    /// <summary>Sets a draw's constants.</summary>
    public static void SetConstants(CommandList commands, in GrassConstants constants) =>
        commands.SetConstants(MemoryMarshal.AsBytes(new ReadOnlySpan<GrassConstants>(in constants)));

    // Draws the ground's top from above: both faces, so a mesh wound either way counts, and the highest wins.
    private PipelineId CreateGround(GroupLayoutId[] groups)
    {
        VertexAttribute[] position = [new(0, VertexFormat.Float32x3, (int)Marshal.OffsetOf<Vertex>(nameof(Vertex.Position)))];
        return Create(new RenderPipelineDescription
        {
            VertexShader = _gpu.CreateShader("grass_ground.vert"),
            FragmentShader = _gpu.CreateShader("grass_ground.frag"),
            Targets = [new ColorTargetState(VulkanFormats.ToGpu(GrassTargets.InfoFormat))],
            Vertices = [new VertexLayout(sizeof(Vertex), PerInstance: false, position)],
            Depth = Depth,
        }, groups);
    }

    // The blades into the G-buffer, both faces, with no cut-outs: a blade is its shape.
    private PipelineId CreateBlades(GroupLayoutId[] groups)
    {
        ColorTargetState[] targets = [.. GBufferPass.ColorFormats.Select(format => new ColorTargetState(VulkanFormats.ToGpu(format)))];
        ReadOnlySpan<uint> solid = [0];
        return Create(new RenderPipelineDescription
        {
            VertexShader = _gpu.CreateShader("grass.vert"),
            FragmentShader = _gpu.CreateShader("grass.frag"),
            Targets = targets,
            Depth = Depth,
            Overrides = solid,
        }, groups);
    }

    // Every grass draw sets the whole of the constants, though a shader may read less of them.
    private PipelineId Create(in RenderPipelineDescription description, GroupLayoutId[] groups) =>
        _gpu.CreateRenderPipeline(description with { Cull = CullMode.None, Groups = groups, ConstantsSize = sizeof(GrassConstants) });

    public void Dispose()
    {
        Scatter.Dispose();
        _gpu.Destroy(Ground);
        _gpu.Destroy(Blades);
        _gpu.Destroy(Shadow);
        _context.DestroySets(_pool, _setLayout);
    }
}
