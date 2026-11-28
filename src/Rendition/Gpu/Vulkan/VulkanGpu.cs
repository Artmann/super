using Rendition.Vulkan;
using Silk.NET.Vulkan;

namespace Rendition.Gpu.Vulkan;

/// <summary>
/// The GPU layer on Vulkan. Until every pass has moved to the layer, passes that have and passes that haven't share
/// a frame: <see cref="Bridge"/> lets a layer pass use what an old pass made, an old pass use what the layer made, and
/// records a layer pass into the frame's command buffer.
/// </summary>
internal sealed unsafe class VulkanGpu : GpuDevice
{
    private readonly VulkanContext _context;
    // What the layer made for each id of these kinds. The layer has no way to destroy a sampler, so each sampler
    // description is made once and handed out again.
    private readonly (IdTable<VulkanShader> Shaders, IdTable<VulkanPipeline> Pipelines, IdTable<Sampler> Samplers, Dictionary<SamplerDescription, SamplerId> SamplerIds) _made =
        (new(), new(), new(), []);
    private readonly (VulkanBindGroups Groups, VulkanQuerySets Queries) _sets;
    // The textures and buffers the layer made, which go into the tables of what was adopted from outside it, so bind
    // groups and the player find both by id.
    private readonly (VulkanImages Images, VulkanBuffers Buffers) _memory;

    public VulkanGpu(VulkanContext context)
    {
        _context = context;
        (IdTable<AdoptedView> Views, IdTable<AdoptedBuffer> Buffers) adopted = (new(), new());
        _sets = (new VulkanBindGroups(context, adopted, _made.Samplers), new VulkanQuerySets(context));
        _memory = (new VulkanImages(context, adopted.Views), new VulkanBuffers(context, adopted.Buffers));
        Bridge = new VulkanBridge(adopted, _sets.Groups, _made.Pipelines, _memory, new VulkanPlayer(context.Api, adopted, _made.Pipelines, _sets));
    }

    public override TextureId CreateTexture(in TextureDescription description) => _memory.Images.Create(description);

    public override ViewId CreateView(TextureId texture, in ViewDescription description) => _memory.Images.CreateView(texture, description);

    public override void Destroy(TextureId texture) => _memory.Images.Destroy(texture);

    public override void WriteTexture(TextureId texture, in TextureWrite write, ReadOnlySpan<byte> bytes) => _memory.Images.Write(texture, write, bytes);

    public override BufferId CreateBuffer(in BufferDescription description) => _memory.Buffers.Create(description);

    public override void WriteBuffer(BufferId buffer, long offset, ReadOnlySpan<byte> bytes) => _memory.Buffers.Write(buffer, offset, bytes);

    public override void Destroy(BufferId buffer) => _memory.Buffers.Destroy(buffer);

    /// <summary>What lets code that isn't on the layer yet use it, and the layer use what that code made.</summary>
    public VulkanBridge Bridge { get; }

    /// <summary>A sampler as <paramref name="description"/> says: the same one for the same description, which lives as long as the device.</summary>
    public override SamplerId CreateSampler(in SamplerDescription description)
    {
        if (_made.SamplerIds.TryGetValue(description, out var made))
        {
            return made;
        }

        var filter = description.Filter == SamplerFilter.Linear ? Filter.Linear : Filter.Nearest;
        var address = description.Address == SamplerAddress.Repeat ? SamplerAddressMode.Repeat : SamplerAddressMode.ClampToEdge;
        var info = new SamplerCreateInfo
        {
            SType = StructureType.SamplerCreateInfo,
            MagFilter = filter,
            MinFilter = filter,
            MipmapMode = description.Mipmapped && description.Filter == SamplerFilter.Linear ? SamplerMipmapMode.Linear : SamplerMipmapMode.Nearest,
            AddressModeU = address,
            AddressModeV = address,
            AddressModeW = address,
            MaxLod = description.Mipmapped ? Vk.LodClampNone : 0f,
        };
        _context.Api.CreateSampler(_context.Device, &info, null, out var sampler).Check();
        var id = new SamplerId(_made.Samplers.Add(sampler));
        _made.SamplerIds[description] = id;
        return id;
    }

    public override ShaderId CreateShader(string name) => new(_made.Shaders.Add(VulkanShader.Load(name)));

    public override PipelineId CreateRenderPipeline(in RenderPipelineDescription description) => CreateRenderPipeline(description, []);

    /// <summary>
    /// A pipeline that uses <paramref name="borrowed"/>'s layout for each group it holds one for, so a set made outside
    /// the layer with that layout can be bound through <see cref="VulkanBridge.Adopt(DescriptorSet)"/>. A default entry leaves the
    /// group to be laid out from the shaders.
    /// </summary>
    public PipelineId CreateRenderPipeline(in RenderPipelineDescription description, ReadOnlySpan<DescriptorSetLayout> borrowed)
    {
        var vertex = _made.Shaders[description.VertexShader.Value];
        VulkanShader[] shaders = description.FragmentShader.Value == 0
            ? [vertex]
            : [vertex, _made.Shaders[description.FragmentShader.Value]];

        var (layout, setLayouts, owned, constantStages) = _sets.Groups.CreatePipelineLayout(shaders, borrowed);
        var targets = description.Targets;
        Span<Format> formats = stackalloc Format[targets.Length];
        Span<PipelineColorBlendAttachmentState> blends = stackalloc PipelineColorBlendAttachmentState[targets.Length];
        VulkanStates.Fill(targets, formats, blends);
        var vertices = description.Vertices;
        Span<VertexInputBindingDescription> bindings = stackalloc VertexInputBindingDescription[vertices.Length];
        Span<VertexInputAttributeDescription> attributes = stackalloc VertexInputAttributeDescription[VulkanStates.AttributeCount(vertices)];
        VulkanStates.Fill(vertices, bindings, attributes);
        var depth = description.Depth;

        // Every state is given, so none of the factory's own choices apply; and so are the override constants,
        // which leaves a shader's defaults alone when there are none, as WebGPU does.
        var pipeline = PipelineFactory.Create(_context, new PipelineDescription
        {
            VertexShader = vertex.Name,
            FragmentShader = shaders.Length > 1 ? shaders[1].Name : null,
            Layout = layout,
            ColorFormats = formats,
            Blends = blends,
            VertexBindings = bindings,
            VertexAttributes = attributes,
            DepthFormat = depth is { } state ? VulkanFormats.Of(state.Format) : Format.Undefined,
            CullMode = VulkanStates.Of(description.Cull),
            Given = new GivenStates(description.Overrides.ToArray(), depth is { } test ? (VulkanStates.Of(test.Compare), test.Write) : null),
        });
        return new PipelineId(_made.Pipelines.Add(new VulkanPipeline(pipeline, layout, setLayouts, owned, shaders, constantStages)));
    }

    public override PipelineId CreateComputePipeline(in ComputePipelineDescription description) => CreateComputePipeline(description, []);

    /// <summary>
    /// A compute pipeline that borrows set layouts as
    /// <see cref="CreateRenderPipeline(in RenderPipelineDescription, ReadOnlySpan{DescriptorSetLayout})"/> does.
    /// </summary>
    public PipelineId CreateComputePipeline(in ComputePipelineDescription description, ReadOnlySpan<DescriptorSetLayout> borrowed)
    {
        var shader = _made.Shaders[description.Shader.Value];
        if (shader.Stage != ShaderStageFlags.ComputeBit)
        {
            throw new ArgumentException($"'{shader.Name}' is not a compute shader.", nameof(description));
        }

        VulkanShader[] shaders = [shader];
        var (layout, setLayouts, owned, constantStages) = _sets.Groups.CreatePipelineLayout(shaders, borrowed);
        var pipeline = PipelineFactory.CreateCompute(_context, shader.Name, layout);
        return new PipelineId(_made.Pipelines.Add(new VulkanPipeline(pipeline, layout, setLayouts, owned, shaders, constantStages)));
    }

    public override BindGroupId CreateBindGroup(PipelineId pipeline, int group, ReadOnlySpan<Bind> binds) =>
        _sets.Groups.Create(_made.Pipelines[pipeline.Value], group, binds);

    public override void Destroy(PipelineId pipeline)
    {
        var entry = _made.Pipelines[pipeline.Value];
        _made.Pipelines.Remove(pipeline.Value);
        entry.Destroy(_context);
    }

    public override void Destroy(BindGroupId bindGroup) => _sets.Groups.Destroy(bindGroup);

    public override QuerySetId CreateQuerySet(int count) => _sets.Queries.Create(count);

    public override bool ReadQuerySet(QuerySetId set, Span<ulong> nanoseconds) => _sets.Queries.Read(set, nanoseconds);

    public override void Destroy(QuerySetId set) => _sets.Queries.Destroy(set);

    public override void Dispose()
    {
        _sets.Groups.Dispose();
        _sets.Queries.Dispose();
        _memory.Images.Dispose();
        _memory.Buffers.Dispose();
        foreach (var pipeline in _made.Pipelines.Items)
        {
            pipeline.Destroy(_context);
        }

        foreach (var sampler in _made.Samplers.Items)
        {
            _context.Api.DestroySampler(_context.Device, sampler, null);
        }
    }
}

/// <summary>The Vulkan format for each of the layer's formats.</summary>
internal static class VulkanFormats
{
    private static readonly Dictionary<GpuFormat, Format> Formats = new()
    {
        [GpuFormat.None] = Format.Undefined,
        [GpuFormat.R8Unorm] = Format.R8Unorm,
        [GpuFormat.R32Float] = Format.R32Sfloat,
        [GpuFormat.Rg16Float] = Format.R16G16Sfloat,
        [GpuFormat.Rgba8Unorm] = Format.R8G8B8A8Unorm,
        [GpuFormat.Rgba8UnormSrgb] = Format.R8G8B8A8Srgb,
        [GpuFormat.Bgra8UnormSrgb] = Format.B8G8R8A8Srgb,
        [GpuFormat.Rg11b10Ufloat] = Format.B10G11R11UfloatPack32,
        [GpuFormat.Rgba16Float] = Format.R16G16B16A16Sfloat,
        [GpuFormat.Rgba32Float] = Format.R32G32B32A32Sfloat,
        [GpuFormat.Depth32Float] = Format.D32Sfloat,
        [GpuFormat.Bc4RUnorm] = Format.BC4UnormBlock,
        [GpuFormat.Bc5RgUnorm] = Format.BC5UnormBlock,
        [GpuFormat.Bc6hRgbUfloat] = Format.BC6HUfloatBlock,
        [GpuFormat.Bc7RgbaUnorm] = Format.BC7UnormBlock,
        [GpuFormat.Bc7RgbaUnormSrgb] = Format.BC7SrgbBlock,
    };

    private static readonly Dictionary<Format, GpuFormat> Back = Formats.ToDictionary(pair => pair.Value, pair => pair.Key);

    public static Format Of(GpuFormat format) => Formats[format];

    /// <summary>The layer's format for a Vulkan one, such as the window's, made outside the layer.</summary>
    public static GpuFormat ToGpu(Format format) =>
        Back.TryGetValue(format, out var gpu) ? gpu : throw new NotSupportedException($"The GPU layer has no format for {format}.");
}
