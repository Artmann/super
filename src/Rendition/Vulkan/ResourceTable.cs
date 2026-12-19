using System.Runtime.InteropServices;
using Rendition.Gpu;

namespace Rendition.Vulkan;

/// <summary>
/// Every texture and material. On Vulkan and Direct3D 12 they sit in one <see cref="IMaterialTable"/> that shaders
/// index directly, so a draw only has to say which material it uses, and thousands of materials cost no extra binding
/// work: binding 0 holds the <see cref="Textures"/>, binding 1 the <see cref="Materials"/> and binding 2 the
/// <see cref="TextureArrays"/>. A backend without the table binds textures by name instead, through <see cref="GroupFor"/>.
/// </summary>
internal sealed class ResourceTable : IDisposable
{
    /// <summary>How many textures the table holds where the GPU allows it. See <see cref="BindlessSlots.Capacity"/>.</summary>
    public const uint WantedTextures = 4096;
    public const uint MaxTextureArrays = 256;

    private readonly GpuDevice _gpu;
    private readonly BufferId _materialBuffer;
    private readonly SamplerId _sampler;
    private readonly Dictionary<(PipelineId Pipeline, int Group), (BindGroupId Group, int Version)> _groups = [];

    /// <summary>The backend's table behind this one, or null on a backend without one, such as the web.</summary>
    public IMaterialTable? Table { get; }

    /// <summary>The Vulkan set behind the table, for the passes only Vulkan runs, or null on every other backend.</summary>
    public BindlessSet? Bindless => Table as BindlessSet;

    /// <summary>
    /// The loaded bake's textures by name, for a backend without a <see cref="Table"/>, or null where the shaders read
    /// them from the table.
    /// </summary>
    public BakeBinds? Baked { get; }

    /// <summary>
    /// The table's layout and group as the GPU layer's ids, for pipelines made with it. Both are 0 without a
    /// <see cref="Table"/>, where the backend reads the layout from the shader.
    /// </summary>
    public (GroupLayoutId Layout, BindGroupId Group) Group { get; }

    /// <summary>
    /// The textures, as many as <see cref="WantedTextures"/>, or fewer on a GPU that allows fewer descriptors in one
    /// set. MoltenVK allows 1212, so the table holds 955 textures there.
    /// </summary>
    public BindlessSlots Textures { get; }

    /// <summary>The texture arrays, <see cref="MaxTextureArrays"/> of them.</summary>
    public BindlessSlots TextureArrays { get; }

    public MaterialTable Materials { get; }

    /// <summary>The table's own plain textures, which can't be destroyed.</summary>
    public MaterialDefaults Defaults { get; }

    /// <summary>The textures a table holds on a GPU that allows <paramref name="perSetDescriptors"/> descriptors in one set.</summary>
    internal static uint TexturesFor(uint perSetDescriptors)
    {
        // The texture arrays and the materials' buffer share the set.
        const uint others = MaxTextureArrays + 1;
        const uint fewest = 256;
        uint room = perSetDescriptors > others ? perSetDescriptors - others : 0;
        return room >= fewest
            ? Math.Min(WantedTextures, room)
            : throw new InvalidOperationException(
                $"This GPU allows {perSetDescriptors} descriptors in one set, too few for the renderer's table of every texture.");
    }

    public ResourceTable(GpuDevice gpu, IMaterialTable? table)
    {
        _gpu = gpu;
        Table = table;
        Baked = table is null ? new BakeBinds(gpu, this) : null;
        Textures = new BindlessSlots((int)(table?.MaxTextures ?? WantedTextures), "textures",
            table is null ? null : (slot, texture, clamp) => table.WriteTexture(0, slot, texture, SamplerKinds.For(texture, clamp)));
        TextureArrays = new BindlessSlots((int)MaxTextureArrays, "texture arrays",
            table is null ? null : (slot, texture, clamp) => table.WriteTexture(2, slot, texture, SamplerKinds.For(texture, clamp)));

        var white = AddTexture(SolidTexture(255, 255, 255));
        Defaults = new MaterialDefaults(
            white, AddTexture(SolidTexture(128, 128, 255)), AddTexture(SolidTexture(128, 128, 128)),
            AddTextureArray(new GpuTexture(gpu, [SolidTexture(255, 255, 255)])));
        Textures.Fallback = white.Index;
        TextureArrays.Fallback = Defaults.WhiteArray.Index;

        _materialBuffer = gpu.CreateBuffer(new BufferDescription(
            (long)MaterialTable.BufferSize, BufferUsage.Storage | BufferUsage.CopyDestination));
        Materials = new MaterialTable((gpu, _materialBuffer), Defaults);
        table?.WriteMaterials(_materialBuffer);
        Group = table?.Group ?? default;
        _sampler = gpu.CreateSampler(new SamplerDescription(SamplerFilter.Linear, SamplerAddress.Repeat));
    }

    /// <summary>
    /// The group a pipeline binds the table through at <paramref name="group"/>. With a <see cref="Table"/> that is the
    /// table's own group. Elsewhere it is a group made the first time a pipeline asks and kept, which binds the materials' buffer and
    /// the plain defaults by the names the web shaders give them: white for colour and for the drawn bake's probe
    /// atlases, unless a bake is loaded, flat for normals, a white array for the shader arrays and the toon ramp. A
    /// pipeline whose shader declares fewer of them binds only those. The group is made again once the loaded bake changes.
    /// </summary>
    public BindGroupId GroupFor(PipelineId pipeline, int group)
    {
        if (Table is not null)
        {
            return Group.Group;
        }

        ref var made = ref CollectionsMarshal.GetValueRefOrAddDefault(_groups, (pipeline, group), out _);
        if (Baked!.Outdated(ref made))
        {
            made.Group = _gpu.CreateBindGroup(pipeline, group, DefaultBinds());
        }

        return made.Group;
    }

    /// <summary>
    /// The defaults by name, for a backend that binds a group per pipeline. See <see cref="GroupFor"/>; a material's own
    /// group starts from them, in <see cref="Passes.MaterialGroups"/>.
    /// </summary>
    internal Bind[] DefaultBinds()
    {
        var white = Textures.TextureAt(Defaults.White.Index).WholeView;
        var flat = Textures.TextureAt(Defaults.FlatNormal.Index).WholeView;
        var whiteArray = TextureArrays.TextureAt(Defaults.WhiteArray.Index).WholeView;
        var binds = new List<Bind> { Bind.Buffer("Materials", _materialBuffer) };
        foreach (string name in (string[])["baseColorTexture", "surfaceTexture", "emissiveTexture", "heightTexture", "detailColorTexture",
            "maskTexture", "occlusionTexture", "shaderTexture0", "shaderTexture1", "shaderTexture2", "shaderTexture3",
            "paperTexture", "imageTexture", "densityTexture"])
        {
            binds.Add(Bind.Image(name, white, _sampler));
        }

        if (Baked is not null)
        {
            binds.AddRange(Baked.Atlases(_sampler));
        }

        binds.Add(Bind.Image("normalTexture", flat, _sampler));
        binds.Add(Bind.Image("detailNormalTexture", flat, _sampler));
        foreach (string name in (string[])["shaderArray0", "shaderArray1", "shaderArray2", "shaderArray3", "toonRampTexture"])
        {
            binds.Add(Bind.Image(name, whiteArray, _sampler));
        }

        return [.. binds];
    }

    /// <summary>
    /// Takes a slot for a texture and points it at the image, read past its edges as <paramref name="edges"/> says. A
    /// full table frees the texture and throws; see <see cref="BindlessSlots.HasRoom"/>.
    /// </summary>
    public TextureHandle AddTexture(GpuTexture texture, TextureEdges edges = TextureEdges.Repeat) =>
        new(Textures.Add(texture, edges == TextureEdges.Clamp));

    /// <summary>Waits for the GPU, so call this while loading rather than during a frame.</summary>
    public TextureHandle AddTexture(TextureData data) => AddTexture(new GpuTexture(_gpu, data));

    /// <summary>Takes a slot for a texture array, the same way as <see cref="AddTexture(GpuTexture, TextureEdges)"/>.</summary>
    public TextureArrayHandle AddTextureArray(GpuTexture texture) => new(TextureArrays.Add(texture));

    public void Dispose()
    {
        foreach (var (group, _) in _groups.Values)
        {
            _gpu.Destroy(group);
        }

        Textures.Dispose();
        TextureArrays.Dispose();
        _gpu.Destroy(_materialBuffer);
        Table?.Dispose();
    }

    private static TextureData SolidTexture(byte r, byte g, byte b) => new()
    {
        Width = 1,
        Height = 1,
        Kind = TextureKind.Linear,
        Mips = [[r, g, b, 255]],
    };
}
