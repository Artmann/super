using Rendition.Gpu;
using Rendition.Vulkan;

namespace Rendition.Passes;

/// <summary>
/// What a scene pass needs to draw through the GPU layer: the groups its pipelines share, the frame's, the materials'
/// and one of the pass's own if it has one, the list its draws record into with the materials bound once, and the
/// pipelines it made. Disposing it destroys those pipelines.
/// </summary>
internal sealed class SceneList : IDisposable
{
    private readonly GpuDevice _gpu;
    private readonly GroupLayoutId[] _groups;
    private readonly int _constantsSize;
    private readonly SceneTarget _target;
    private readonly List<PipelineVariants> _made = [];

    // Each material's own group, where there's no bindless table to bind them all at once.
    private readonly MaterialGroups? _materials;

    /// <summary>
    /// Group 0 is the frame's <paramref name="frame"/> and group 1 the materials' <paramref name="resources"/>, which
    /// every draw recorded through <see cref="Begin()"/> binds. A pass with a group of its own gives it as
    /// <paramref name="own"/>, group 2. Draws set <paramref name="constantsSize"/> bytes of constants.
    /// </summary>
    public SceneList(
        GpuDevice gpu, GroupLayoutId frame, ResourceTable resources, GroupLayoutId own = default,
        int constantsSize = SceneDraws.ConstantsSize)
    {
        _gpu = gpu;
        var materials = resources.Group.Layout;
        _groups = own.Value == 0 ? [frame, materials] : [frame, materials, own];
        _constantsSize = constantsSize;
        _materials = resources.Bindless is null ? new MaterialGroups(gpu, resources) : null;
        _target = new SceneTarget(new CommandList(), _materials ?? (MaterialBinding)new GlobalMaterialBinding(resources));
    }

    /// <summary>Empties the list and returns it, with the materials, to record draws into.</summary>
    public SceneTarget Begin()
    {
        _target.Commands.Reset();
        return _target;
    }

    /// <summary>Returns <paramref name="list"/>, with the materials, to record draws straight into, as a pass on the frame's list does.</summary>
    public SceneTarget Begin(CommandList list) => new(list, _target.Materials);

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

    public void Dispose()
    {
        _materials?.Dispose();
        foreach (var (culled, twoSided) in _made)
        {
            _gpu.Destroy(twoSided);
            if (twoSided != culled)
            {
                _gpu.Destroy(culled);
            }
        }
    }
}
