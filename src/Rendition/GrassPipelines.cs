using System.Runtime.InteropServices;
using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// The grass's pipelines and the layout of the group they share: the scatter, the ground map's draw, and the blades'
/// draws into the G-buffer and the shadow maps, all handed to the GPU layer. See "Grass" in docs/design/surfaces.md.
/// </summary>
internal sealed unsafe class GrassPipelines : IDisposable
{
    // Reversed-Z, written: what every grass draw tests against.
    private static readonly DepthState Depth = new(GpuFormat.Depth32Float, CompareFunction.Greater, Write: true);

    private readonly GpuDevice _gpu;
    private readonly ResourceTable _resources;

    public GrassPipelines(SceneStores stores)
    {
        _gpu = stores.Gpu;
        Layout = CreateLayout(_gpu);
        GroupLayoutId[] groups = [stores.Kit.FrameGroup, stores.Resources.Group.Layout, Layout];
        _resources = stores.Resources;

        Scatter = new ComputePass(_gpu, "grass_scatter.comp", groups);
        Ground = CreateGround(groups);
        Blades = CreateBlades(groups);

        // Both faces of a blade cast, and only its depth is drawn.
        Shadow = Create(new RenderPipelineDescription { VertexShader = _gpu.CreateShader("grass_shadow.vert"), Targets = [], Depth = Depth }, groups);
    }

    /// <summary>The layout of the grass's own group, the pipelines' group 2, which <see cref="GrassTargets"/> fills for each slot.</summary>
    public GroupLayoutId Layout { get; }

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
    /// the grass's own <paramref name="grass"/>, in that order, for <paramref name="pipeline"/>.
    /// </summary>
    public void Groups(Span<BindGroupId> groups, PipelineId pipeline, BindGroupId frameSet, BindGroupId grass)
    {
        groups[0] = frameSet;
        groups[1] = _resources.GroupFor(pipeline, 1);
        groups[2] = grass;
    }

    /// <summary>Sets a draw's constants.</summary>
    public static void SetConstants(CommandList commands, in GrassConstants constants) =>
        commands.SetConstants(MemoryMarshal.AsBytes(new ReadOnlySpan<GrassConstants>(in constants)));

    // The uniforms, the squares, the blades, the draws' arguments and the ground map's height and info, as grass.glsl and
    // grass_scatter.comp number them.
    private static GroupLayoutId CreateLayout(GpuDevice gpu)
    {
        const ShaderStages compute = ShaderStages.Compute;
        return gpu.CreateGroupLayout(
        [
            new("grass", 0, ResourceKind.UniformBuffer, ShaderStages.Vertex | ShaderStages.Fragment | compute),
            new("GrassTiles", 1, ResourceKind.StorageBuffer, compute),
            new("GrassBlades", 2, ResourceKind.StorageBuffer, compute | ShaderStages.Vertex),
            new("args", 3, ResourceKind.StorageBuffer, compute),
            new("groundHeight", 4, ResourceKind.ImageWithSampler, compute),
            new("groundInfo", 5, ResourceKind.ImageWithSampler, compute),
        ]);
    }

    // Draws the ground's top from above: both faces, so a mesh wound either way counts, and the highest wins.
    private PipelineId CreateGround(GroupLayoutId[] groups)
    {
        VertexAttribute[] position = [new(0, VertexFormat.Float32x3, (int)Marshal.OffsetOf<Vertex>(nameof(Vertex.Position)))];
        return Create(new RenderPipelineDescription
        {
            VertexShader = _gpu.CreateShader("grass_ground.vert"),
            FragmentShader = _gpu.CreateShader("grass_ground.frag"),
            Targets = [new ColorTargetState(GrassTargets.InfoFormat)],
            Vertices = [new VertexLayout(sizeof(Vertex), PerInstance: false, position)],
            Depth = Depth,
        }, groups);
    }

    // The blades into the G-buffer, both faces, with no cut-outs: a blade is its shape.
    private PipelineId CreateBlades(GroupLayoutId[] groups)
    {
        ColorTargetState[] targets = [.. GBufferPass.ColorFormats.Select(format => new ColorTargetState(format))];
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
        _gpu.Destroy(Layout);
    }
}
