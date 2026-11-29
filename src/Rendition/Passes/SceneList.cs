using Silk.NET.Vulkan;
using Rendition.Gpu;
using Rendition.Gpu.Vulkan;
using Rendition.Vulkan;

namespace Rendition.Passes;

/// <summary>
/// What a scene pass needs to draw through the GPU layer: the groups its pipelines share, the frame's, the materials'
/// and one of the pass's own if it has one, the list its draws record into with the materials bound once, and the
/// pipelines it made. Disposing it destroys those pipelines.
/// </summary>
internal sealed class SceneList : IDisposable
{
    private readonly VulkanContext _context;
    private readonly VulkanGpu _gpu;
    private readonly GroupLayoutId[] _groups;
    private readonly int _constantsSize;
    private readonly SceneTarget _target;
    private readonly List<PipelineVariants> _made = [];
    private PipelineLayout _adoptedLayout;

    /// <summary>
    /// Group 0 is the frame's <paramref name="frame"/> and group 1 the materials' <paramref name="resources"/>, which
    /// every draw recorded through <see cref="Begin()"/> binds. A pass with a group of its own gives it as
    /// <paramref name="own"/>, group 2. Draws set <paramref name="constantsSize"/> bytes of constants.
    /// </summary>
    public SceneList(
        (VulkanContext Context, VulkanGpu Gpu) device, GroupLayoutId frame, ResourceTable resources, GroupLayoutId own = default,
        int constantsSize = SceneDraws.ConstantsSize)
    {
        (_context, _gpu) = device;
        var materials = device.Gpu.Bridge.Adopt(resources.Layout);
        _groups = own.Value == 0 ? [frame, materials] : [frame, materials, own];
        _constantsSize = constantsSize;
        _target = new SceneTarget(new CommandList(), new GlobalMaterialBinding(device.Gpu, resources));
    }

    /// <summary>Empties the list and returns it, with the materials, to record draws into.</summary>
    public SceneTarget Begin()
    {
        _target.Commands.Reset();
        return _target;
    }

    /// <summary>
    /// Returns <paramref name="list"/>, with the materials, to record draws straight into, as a pass on the frame's list
    /// does. <see cref="Play"/> has nothing of it to play.
    /// </summary>
    public SceneTarget Begin(CommandList list) => new(list, _target.Materials);

    /// <summary>
    /// Plays what was recorded since <see cref="Begin()"/> into <paramref name="cmd"/>: a whole pass, or draws into the
    /// rendering a probe capture began by hand.
    /// </summary>
    public void Play(CommandBuffer cmd) => _gpu.Bridge.Play(_target.Commands, cmd);

    /// <summary>
    /// Makes <paramref name="description"/> with the list's groups and constants twice, culling back faces and drawing
    /// both, or once, drawing both, when it doesn't <paramref name="cull"/>. The list destroys them when disposed.
    /// </summary>
    public PipelineVariants Make(in RenderPipelineDescription description, bool cull = true)
    {
        var twoSided = _gpu.CreateRenderPipeline(description with { Cull = CullMode.None, Groups = _groups, ConstantsSize = _constantsSize });
        var culled = cull
            ? _gpu.CreateRenderPipeline(description with { Cull = CullMode.Back, Groups = _groups, ConstantsSize = _constantsSize })
            : twoSided;
        var variants = new PipelineVariants(culled, twoSided);
        _made.Add(variants);
        return variants;
    }

    /// <summary>
    /// The layout for a pipeline the pass builds itself, as a probe capture drawing six faces at once does, which the
    /// layer has no way to: the list's groups and constants, for every stage that <see cref="SceneDraws.PushStages"/>
    /// names. Made the first time it is asked for.
    /// </summary>
    public PipelineLayout AdoptedLayout
    {
        get
        {
            if (_adoptedLayout.Handle == 0)
            {
                _adoptedLayout = _context.CreatePipelineLayout(SetLayouts(), new PushConstantRange(SceneDraws.PushStages, 0, (uint)_constantsSize));
            }

            return _adoptedLayout;
        }
    }

    /// <summary>
    /// Builds <paramref name="description"/> by hand with <see cref="AdoptedLayout"/>, twice or once as
    /// <see cref="Make"/> does, for what the layer can't make, and hands it to the layer. The list destroys them when
    /// disposed.
    /// </summary>
    public PipelineVariants Adopt(PipelineDescription description, bool cull = true)
    {
        description.Layout = AdoptedLayout;
        var twoSided = AdoptOne(description with { TwoSided = true });
        var variants = new PipelineVariants(cull ? AdoptOne(description with { TwoSided = false }) : twoSided, twoSided);
        _made.Add(variants);
        return variants;
    }

    private PipelineId AdoptOne(PipelineDescription description) =>
        _gpu.Bridge.Adopt(PipelineFactory.Create(_context, description), AdoptedLayout, SetLayouts(), SceneDraws.PushStages);

    private DescriptorSetLayout[] SetLayouts() => [.. _groups.Select(_gpu.Bridge.SetLayoutOf)];

    public unsafe void Dispose()
    {
        foreach (var (culled, twoSided) in _made)
        {
            _gpu.Destroy(twoSided);
            if (twoSided != culled)
            {
                _gpu.Destroy(culled);
            }
        }

        if (_adoptedLayout.Handle != 0)
        {
            _context.Api.DestroyPipelineLayout(_context.Device, _adoptedLayout, null);
        }
    }
}
