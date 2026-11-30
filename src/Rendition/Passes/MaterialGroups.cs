using Rendition.Gpu;
using Rendition.Vulkan;

namespace Rendition.Passes;

/// <summary>
/// A bind group for each material and pipeline that draws it, on a backend without the bindless table, such as the
/// browser's. Group 1 binds the material's own textures by the names the web shaders give them, over the table's
/// defaults, with the table's plain textures where the material names none, as on Vulkan. A group is made the first
/// time a pipeline draws the material, and made again, the old one destroyed, once the material is changed or a texture
/// it names is freed. Disposing it destroys the groups it made.
/// </summary>
internal sealed class MaterialGroups(GpuDevice gpu, ResourceTable table) : MaterialBinding, IDisposable
{
    // The name each of a material's texture slots binds as, in the order of MaterialSlots.TexturesOf. The toon ramp,
    // slot 9, is null: the lighting pass reads it, not the material's group.
    private static readonly string?[] TextureNames =
    [
        "baseColorTexture", "normalTexture", "surfaceTexture", "emissiveTexture", "heightTexture", "detailColorTexture",
        "detailNormalTexture", "maskTexture", "occlusionTexture", null,
        "shaderTexture0", "shaderTexture1", "shaderTexture2", "shaderTexture3",
    ];

    private static readonly string[] ArrayNames = ["shaderArray0", "shaderArray1", "shaderArray2", "shaderArray3"];

    private readonly Dictionary<(PipelineId Pipeline, int Material), Made> _made = [];

    // The views a material names now, filled again on each check, so a texture arriving anywhere costs no allocation
    // for the materials it doesn't touch. Copied only when a group is made.
    private readonly ViewId[] _views = new ViewId[TextureNames.Length + ArrayNames.Length];

    public override BindGroupId For(PipelineId pipeline, MaterialHandle material)
    {
        var stamp = new Stamp(table.Materials.Slots.WritesOf(material), table.Textures.Changes, table.TextureArrays.Changes);
        _made.TryGetValue((pipeline, material.Index), out var made);
        if (made is not null && made.Stamp == stamp)
        {
            return made.Group;
        }

        FillViews(material);
        if (made is not null && _views.AsSpan().SequenceEqual(made.Views))
        {
            // Something else changed: this material's group still holds what it names.
            made.Stamp = stamp;
            return made.Group;
        }

        if (made is not null)
        {
            gpu.Destroy(made.Group);
        }

        var views = _views.ToArray();
        var group = gpu.CreateBindGroup(pipeline, 1, BindsOf(views));
        _made[(pipeline, material.Index)] = new Made(group, stamp, views);
        return group;
    }

    public void Dispose()
    {
        foreach (var made in _made.Values)
        {
            gpu.Destroy(made.Group);
        }

        _made.Clear();
    }

    // Fills _views with the view each named slot binds, texture slots then arrays, in the order of TextureNames and ArrayNames.
    private void FillViews(MaterialHandle material)
    {
        var textures = table.Materials.Slots.TexturesOf(material);
        var arrays = table.Materials.Slots.ArraysOf(material);
        for (int i = 0; i < textures.Length; i++)
        {
            _views[i] = ViewAt(table.Textures, textures[i] >= 0 ? textures[i] : DefaultFor(i));
        }

        for (int i = 0; i < arrays.Length; i++)
        {
            _views[TextureNames.Length + i] = ViewAt(table.TextureArrays, arrays[i] >= 0 ? arrays[i] : table.Defaults.WhiteArray.Index);
        }
    }

    // The plain texture a slot reads where the material names none, as GpuMaterials gives it on Vulkan.
    private int DefaultFor(int slot) => slot switch
    {
        1 or 6 => table.Defaults.FlatNormal.Index,
        5 => table.Defaults.Grey.Index,
        _ => table.Defaults.White.Index,
    };

    // A freed slot reads the fallback, as its bindless descriptor does on Vulkan.
    private static ViewId ViewAt(BindlessSlots slots, int slot) =>
        (slots.IsLive(slot) || slots.IsDying(slot) ? slots.TextureAt(slot) : slots.TextureAt(slots.Fallback)).WholeView;

    private Bind[] BindsOf(ViewId[] views)
    {
        var binds = table.DefaultBinds();
        for (int i = 0; i < binds.Length; i++)
        {
            int at = Array.IndexOf(TextureNames, binds[i].Name);
            if (at < 0)
            {
                at = Array.IndexOf(ArrayNames, binds[i].Name);
                at = at < 0 ? -1 : TextureNames.Length + at;
            }

            if (at >= 0)
            {
                binds[i] = Bind.Image(binds[i].Name, views[at], binds[i].Sampler);
            }
        }

        return binds;
    }

    // What a group was made from: the material's writes and the slots' changes when it was last checked.
    private readonly record struct Stamp(int Material, int Textures, int Arrays);

    private sealed class Made(BindGroupId group, Stamp stamp, ViewId[] views)
    {
        public BindGroupId Group { get; } = group;

        public Stamp Stamp { get; set; } = stamp;

        public ViewId[] Views { get; } = views;
    }
}
