using Rendition.Gpu;
using Rendition.Vulkan;

namespace Rendition.Passes;

/// <summary>
/// The bind group a scene draw's material reads through, group 1 of the scene's pipelines. On Vulkan every material is
/// in one bindless table; a backend without bindless arrays gives each material a group of its own, made for the
/// pipeline that draws it.
/// </summary>
internal abstract class MaterialBinding
{
    public abstract BindGroupId For(PipelineId pipeline, MaterialHandle material);
}

/// <summary>
/// Every material through the resource table's group: its one bindless set on Vulkan, or the defaults it binds for each
/// pipeline elsewhere. See <see cref="ResourceTable.GroupFor"/>. Without the bindless set, scene passes bind each
/// material's own group through <see cref="MaterialGroups"/> instead.
/// </summary>
internal sealed class GlobalMaterialBinding(ResourceTable table) : MaterialBinding
{
    public override BindGroupId For(PipelineId pipeline, MaterialHandle material) => table.GroupFor(pipeline, 1);
}
