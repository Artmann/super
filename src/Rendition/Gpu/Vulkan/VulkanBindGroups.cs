using Rendition.Vulkan;
using Silk.NET.Vulkan;

namespace Rendition.Gpu.Vulkan;

/// <summary>One compiled shader and the bindings it declares.</summary>
internal sealed record VulkanShader(string Name, ShaderLayout Layout, ShaderStageFlags Stage)
{
    public static VulkanShader Load(string name)
    {
        var stage = Path.GetExtension(name) switch
        {
            ".vert" => ShaderStageFlags.VertexBit,
            ".frag" => ShaderStageFlags.FragmentBit,
            ".comp" => ShaderStageFlags.ComputeBit,
            _ => throw new ArgumentException($"'{name}' is not a .vert, .frag or .comp shader.", nameof(name)),
        };
        return new VulkanShader(name, ShaderLayout.Load(name), stage);
    }

    /// <summary>
    /// A fragment or vertex shader from its compiled code, laid out from that code. Code that is optimized keeps no names, so
    /// its bindings can only be checked against a lent layout, not bound by name.
    /// </summary>
    public static VulkanShader FromCode(byte[] code, ShaderStages stage, string? name)
    {
        string shown = name ?? "Shader code";
        if (stage is not (ShaderStages.Fragment or ShaderStages.Vertex))
        {
            throw new ArgumentException($"'{shown}' is a {stage} shader, and only vertex and fragment shaders can be made from code.", nameof(stage));
        }

        const uint spirvMagic = 0x07230203;
        if (code.Length < 20 || code.Length % sizeof(uint) != 0 || BitConverter.ToUInt32(code, 0) != spirvMagic)
        {
            throw new ArgumentException($"'{shown}' is not compiled SPIR-V code.", nameof(code));
        }

        var bit = stage == ShaderStages.Vertex ? ShaderStageFlags.VertexBit : ShaderStageFlags.FragmentBit;
        return new VulkanShader(shown, ShaderLayout.FromSpirv(code), bit) { Code = code, SourceFile = name };
    }

    /// <summary>The compiled code the shader was made from, or null for one read from the shaders folder.</summary>
    public byte[]? Code { get; init; }

    /// <summary>The compiled file <see cref="Code"/> came from, for live shader reload to read again, or null.</summary>
    public string? SourceFile { get; init; }
}

/// <summary>
/// A pipeline with the set layouts it was made with. <see cref="Owned"/> says which of them the GPU layer laid out
/// from the shaders; the rest were lent by a pass that hasn't moved to the layer, and stay that pass's to destroy.
/// </summary>
internal sealed record VulkanPipeline(
    LivePipeline Pipeline, PipelineLayout Layout, DescriptorSetLayout[] SetLayouts, bool[] Owned, VulkanShader[] Shaders,
    ShaderStageFlags ConstantStages)
{
    /// <summary>The shader errors name: the fragment shader when there is one.</summary>
    public string Name => Shaders[^1].Name;

    public PipelineBindPoint BindPoint =>
        Shaders[0].Stage == ShaderStageFlags.ComputeBit ? PipelineBindPoint.Compute : PipelineBindPoint.Graphics;

    /// <summary>Destroys the pipeline, its layout and the set layouts the layer made for it, but not lent ones.</summary>
    public unsafe void Destroy(VulkanContext context)
    {
        Pipeline.Destroy();
        context.Api.DestroyPipelineLayout(context.Device, Layout, null);

        for (int group = 0; group < SetLayouts.Length; group++)
        {
            if (Owned[group])
            {
                context.Api.DestroyDescriptorSetLayout(context.Device, SetLayouts[group], null);
            }
        }
    }
}

/// <summary>
/// An image view made outside the layer, with what the layer needs to move its image between layouts. A
/// <see cref="ReadOnlyDepth"/> view is depth that rests in <see cref="ImageLayout.DepthReadOnlyOptimal"/> and is only sampled.
/// A <see cref="Held"/> view is drawn to in the layout its caller leaves it in, and left there: the window's image is
/// one, and so is a G-buffer target while the passes that move it are outside the layer.
/// A <see cref="Storage"/> image is one compute shaders write; it rests in <see cref="ImageLayout.General"/> between passes
/// so it can be written and read without moving, and render passes can't draw to it.
/// A view drawn to covers one <see cref="Mip"/> of <see cref="Layers"/> layers from <see cref="Layer"/>, which is all a pass
/// moves; a pass draws to a view of several layers once per layer at the same time, through multiview.
/// </summary>
internal readonly record struct AdoptedView(
    ImageView View, Image Image, GpuExtent Extent, bool ReadOnlyDepth = false, bool Held = false, bool Storage = false, uint Mip = 0, uint Layer = 0,
    uint Layers = 1)
{
    /// <summary>
    /// This view as <paramref name="read"/> rests it: depth read while attached read-only rests in
    /// <see cref="ImageLayout.DepthReadOnlyOptimal"/>, and an image compute writes in <see cref="ImageLayout.General"/>.
    /// </summary>
    public AdoptedView ReadAs(ImageRead read) => read switch
    {
        ImageRead.AttachedDepth => this with { ReadOnlyDepth = true },
        ImageRead.Stored => this with { Storage = true },
        _ => this,
    };
}

/// <summary>A buffer made outside the layer, and how many bytes of it bind groups and clears see.</summary>
internal readonly record struct AdoptedBuffer(Silk.NET.Vulkan.Buffer Buffer, long Size);

/// <summary>
/// A descriptor set, the pool it came from when the layer made it, and the storage views it holds of textures that
/// rest out of General, which each dispatch moves there and back. An adopted set has no pool and moves nothing.
/// </summary>
internal readonly record struct VulkanBindGroup(DescriptorSet Set, DescriptorPool Pool, StorageMove[] Moves);

/// <summary>One mip of the layers of an image that rests in <see cref="Resting"/>, which a compute shader writes in General.</summary>
internal readonly record struct StorageMove(Image Image, ImageLayout Resting, uint Mip, uint Layer, uint Layers);

/// <summary>
/// Lays out descriptor sets from what the shaders declare, and fills bind groups by binding name. Each bind group
/// gets a pool of its own, sized to it, so destroying one frees it at once.
/// </summary>
internal sealed unsafe class VulkanBindGroups(
    VulkanContext context,
    (IdTable<AdoptedView> Views, IdTable<AdoptedBuffer> Buffers) resources,
    (IdTable<Sampler> Samplers, VulkanGroupLayouts Layouts) made) : IDisposable
{
    private static readonly Dictionary<ResourceKind, DescriptorType> Types = new()
    {
        [ResourceKind.UniformBuffer] = DescriptorType.UniformBuffer,
        [ResourceKind.StorageBuffer] = DescriptorType.StorageBuffer,
        [ResourceKind.SampledImage] = DescriptorType.SampledImage,
        [ResourceKind.StorageImage] = DescriptorType.StorageImage,
        [ResourceKind.Sampler] = DescriptorType.Sampler,
        [ResourceKind.ImageWithSampler] = DescriptorType.CombinedImageSampler,
        [ResourceKind.Structure] = DescriptorType.AccelerationStructureKhr,
    };

    private readonly IdTable<VulkanBindGroup> _groups = new();
    private readonly Dictionary<ulong, BindGroupId> _adopted = [];

    public DescriptorSet this[BindGroupId group] => _groups[group.Value].Set;

    /// <summary>The storage views <paramref name="group"/> holds that a dispatch moves to General and back.</summary>
    public StorageMove[] MovesOf(BindGroupId group) => _groups[group.Value].Moves;

    /// <summary>The descriptor type for each kind of resource a shader declares.</summary>
    public static DescriptorType TypeOf(ResourceKind kind) => Types[kind];

    /// <summary>
    /// The pipeline layout for <paramref name="shaders"/>: one set layout per group they use, from 0 to the highest, and
    /// push constants as big as the biggest block, or <paramref name="constantsSize"/> when that is bigger, for every stage
    /// that reads them, or every stage when none does. Where <paramref name="lent"/> holds a layout for a group, that one is
    /// used, once the shaders find what they need in it.
    /// </summary>
    public (PipelineLayout Layout, DescriptorSetLayout[] SetLayouts, bool[] Owned, ShaderStageFlags ConstantStages) CreatePipelineLayout(
        VulkanShader[] shaders, ReadOnlySpan<GroupLayoutId> lent, int constantsSize = 0)
    {
        var setLayouts = CreateLayouts(shaders, lent, out bool[] owned);
        var constantStages = ShaderStageFlags.None;
        foreach (var shader in shaders.Where(shader => shader.Layout.ConstantsSize > 0))
        {
            constantStages |= shader.Stage;
            constantsSize = Math.Max(constantsSize, shader.Layout.ConstantsSize);
        }

        if (constantStages == ShaderStageFlags.None && constantsSize > 0)
        {
            constantStages = shaders.Aggregate(ShaderStageFlags.None, (stages, shader) => stages | shader.Stage);
        }

        PushConstantRange? range = constantsSize > 0 ? new PushConstantRange(constantStages, 0, (uint)constantsSize) : null;
        return (context.CreatePipelineLayout(setLayouts, range), setLayouts, owned, constantStages);
    }

    private DescriptorSetLayout[] CreateLayouts(VulkanShader[] shaders, ReadOnlySpan<GroupLayoutId> lent, out bool[] owned)
    {
        int count = lent.Length;
        foreach (var shader in shaders)
        {
            foreach (var named in shader.Layout.Bindings)
            {
                count = Math.Max(count, named.Binding.Group + 1);
            }
        }

        var layouts = new DescriptorSetLayout[count];
        owned = new bool[count];
        for (int group = 0; group < count; group++)
        {
            owned[group] = group >= lent.Length || lent[group].Value == 0;
            layouts[group] = owned[group] ? CreateLayout(shaders, group) : made.Layouts.Lend(lent[group], shaders, group);
        }

        return layouts;
    }

    private DescriptorSetLayout CreateLayout(VulkanShader[] shaders, int group)
    {
        var bindings = new SortedDictionary<int, DescriptorSetLayoutBinding>();
        foreach (var shader in shaders)
        {
            foreach (var (name, binding) in shader.Layout.Bindings.Where(named => named.Binding.Group == group))
            {
                if (binding.Count == 0)
                {
                    throw new NotSupportedException($"'{name}' in '{shader.Name}' is an array without a size, which the GPU layer can't bind yet.");
                }

                var entry = bindings.GetValueOrDefault(binding.Binding,
                    new DescriptorSetLayoutBinding((uint)binding.Binding, Types[binding.Kind], (uint)binding.Count, ShaderStageFlags.None));
                entry.StageFlags |= shader.Stage;
                bindings[binding.Binding] = entry;
            }
        }

        return context.CreateSetLayout(bindings.Values.ToArray());
    }

    public BindGroupId Create(VulkanPipeline pipeline, int group, ReadOnlySpan<Bind> binds)
    {
        if (group < 0 || group >= pipeline.SetLayouts.Length || !pipeline.Owned[group])
        {
            throw new ArgumentOutOfRangeException(nameof(group), $"Group {group} of '{pipeline.Name}' is not one the GPU layer laid out.");
        }

        var found = new (int Binding, ResourceKind Kind)[binds.Length];
        for (int i = 0; i < binds.Length; i++)
        {
            var binding = Find(pipeline, binds[i].Name, group);
            found[i] = (binding.Binding, binding.Kind);
        }

        return Fill((pipeline.SetLayouts[group], false), found, binds, pipeline.Name);
    }

    /// <inheritdoc cref="GpuDevice.CreateBindGroup(GroupLayoutId, ReadOnlySpan{Bind})"/>
    public BindGroupId Create(GroupLayoutId layout, ReadOnlySpan<Bind> binds)
    {
        var shared = made.Layouts[layout];
        var entries = shared.Entries
            ?? throw new ArgumentException("A group layout adopted from outside the layer has no names to bind by.", nameof(layout));
        var found = new (int Binding, ResourceKind Kind)[binds.Length];
        for (int i = 0; i < binds.Length; i++)
        {
            string name = binds[i].Name;
            var entry = entries.FirstOrDefault(entry => entry.Name == name);
            found[i] = entry.Name is not null
                ? (entry.Binding, entry.Kind)
                : throw new ArgumentException($"The group layout has no entry named '{name}'.", nameof(binds));
        }

        return Fill((shared.Layout, shared.UpdateAfterBind), found, binds, "the group layout");
    }

    // A set of the layout, in a pool of its own, with each bind written to the binding found for it. Errors name maker.
    private BindGroupId Fill(
        (DescriptorSetLayout Layout, bool AfterBind) layout, (int Binding, ResourceKind Kind)[] found, ReadOnlySpan<Bind> binds, string maker)
    {
        var sizes = found.Select(binding => new DescriptorPoolSize(Types[binding.Kind], 1)).ToArray();
        var pool = context.CreateDescriptorPool(layout.AfterBind ? DescriptorPoolCreateFlags.UpdateAfterBindBit : 0, 1, sizes);
        var set = context.AllocateSet(pool, layout.Layout);
        var images = stackalloc DescriptorImageInfo[binds.Length];
        var buffers = stackalloc DescriptorBufferInfo[binds.Length];
        var writes = stackalloc WriteDescriptorSet[binds.Length];
        var moves = new List<StorageMove>();
        for (int i = 0; i < binds.Length; i++)
        {
            var type = Types[found[i].Kind];
            if (found[i].Kind is ResourceKind.UniformBuffer or ResourceKind.StorageBuffer)
            {
                var buffer = resources.Buffers[BufferOf(binds[i], maker).Value];
                buffers[i] = new DescriptorBufferInfo(buffer.Buffer, 0, (ulong)buffer.Size);
                writes[i] = Descriptors.BufferWrite(set, (uint)found[i].Binding, &buffers[i], type);
            }
            else
            {
                var view = resources.Views[ViewOf(binds[i], maker).Value].ReadAs(binds[i].Read);
                var sampler = binds[i].Sampler.Value == 0 ? default : made.Samplers[binds[i].Sampler.Value];
                images[i] = new DescriptorImageInfo(sampler, view.View, Described(view, found[i].Kind, moves));
                writes[i] = Descriptors.ImageWrite(set, (uint)found[i].Binding, type, &images[i]);
            }
        }

        context.Api.UpdateDescriptorSets(context.Device, (uint)binds.Length, writes, 0, null);
        return new BindGroupId(_groups.Add(new VulkanBindGroup(set, pool, [.. moves])));
    }

    /// <summary>
    /// The layout <paramref name="view"/>'s descriptor says it is in: where it rests, or General for a storage image a
    /// shader writes. A storage view of a texture the layer made to rest elsewhere is added to <paramref name="moves"/>,
    /// for each dispatch to move there and back; one adopted without its image is moved by its owner.
    /// </summary>
    private static ImageLayout Described(AdoptedView view, ResourceKind kind, List<StorageMove> moves)
    {
        if (kind != ResourceKind.StorageImage || view.Storage)
        {
            return RestingLayout(view);
        }

        if (view.Image.Handle != 0)
        {
            moves.Add(new StorageMove(view.Image, RestingLayout(view), view.Mip, view.Layer, view.Layers));
        }

        return ImageLayout.General;
    }

    /// <summary>The layout an adopted view's image rests in, which its descriptors say it is in.</summary>
    private static ImageLayout RestingLayout(AdoptedView view) => view switch
    {
        { ReadOnlyDepth: true } => ImageLayout.DepthReadOnlyOptimal,
        { Storage: true } => ImageLayout.General,
        _ => ImageLayout.ShaderReadOnlyOptimal,
    };

    private static BufferId BufferOf(in Bind bind, string maker) => bind.BufferId.Value != 0
        ? bind.BufferId
        : throw new ArgumentException($"'{bind.Name}' in '{maker}' is a buffer; bind it with Bind.Buffer.");

    private static ViewId ViewOf(in Bind bind, string maker) => bind.View.Value != 0
        ? bind.View
        : throw new ArgumentException($"'{bind.Name}' in '{maker}' is an image; bind it with Bind.Image or Bind.StorageImage.");

    private static ShaderBinding Find(VulkanPipeline pipeline, string name, int group)
    {
        foreach (var shader in pipeline.Shaders)
        {
            if (!shader.Layout.TryFind(name, out var binding))
            {
                continue;
            }

            if (binding.Group != group)
            {
                throw new ArgumentException($"Shader '{pipeline.Name}' has '{name}' in group {binding.Group}, not group {group}.");
            }

            return binding;
        }

        throw new ArgumentException($"Shader '{pipeline.Name}' has no binding named '{name}'.");
    }

    /// <summary>
    /// A set made outside the layer, for a layer pass to bind beside its own until every pass has moved. Adopting the
    /// same set again gives the same id, so a pass can adopt the frame's sets every frame without the table growing.
    /// </summary>
    public BindGroupId Adopt(DescriptorSet set)
    {
        if (!_adopted.TryGetValue(set.Handle, out var id))
        {
            id = new BindGroupId(_groups.Add(new VulkanBindGroup(set, default, [])));
            _adopted[set.Handle] = id;
        }

        return id;
    }

    public void Destroy(BindGroupId group)
    {
        var entry = _groups[group.Value];
        _groups.Remove(group.Value);
        _adopted.Remove(entry.Set.Handle);
        DestroyPool(entry);
    }

    private void DestroyPool(VulkanBindGroup group)
    {
        if (group.Pool.Handle != 0)
        {
            context.Api.DestroyDescriptorPool(context.Device, group.Pool, null);
        }
    }

    public void Dispose()
    {
        foreach (var group in _groups.Items)
        {
            DestroyPool(group);
        }
    }
}
