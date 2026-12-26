using Rendition.Vulkan;
using Silk.NET.Vulkan;

namespace Rendition.Gpu.Vulkan;

/// <summary>
/// The shaders, pipelines and samplers the layer made, by id, and the bind groups made for those pipelines. The layer
/// has no way to destroy a sampler, so each sampler description is made once and handed out again.
/// </summary>
internal sealed unsafe class VulkanPipelines : IDisposable
{
    private readonly VulkanContext _context;
    private readonly IdTable<VulkanShader> _shaders = new();
    private readonly Dictionary<SamplerDescription, SamplerId> _samplerIds = [];

    public VulkanPipelines(VulkanContext context, (IdTable<AdoptedView> Views, IdTable<AdoptedBuffer> Buffers) adopted)
    {
        _context = context;
        Layouts = new VulkanGroupLayouts(context);
        Groups =new VulkanBindGroups(context, adopted, (Samplers, Layouts));
    }

    /// <summary>The pipelines the layer made or adopted.</summary>
    public IdTable<VulkanPipeline> Pipelines { get; } = new();

    /// <summary>The samplers the layer made.</summary>
    public IdTable<Sampler> Samplers { get; } = new();

    /// <summary>The bind groups made for the pipelines, and the sets adopted as groups.</summary>
    public VulkanBindGroups Groups { get; }

    /// <summary>The group layouts pipelines share.</summary>
    public VulkanGroupLayouts Layouts { get; }

    /// <inheritdoc cref="GpuDevice.CreateShader(string)"/>
    public ShaderId CreateShader(string name) => new(_shaders.Add(VulkanShader.Load(name)));

    /// <inheritdoc cref="GpuDevice.CreateShader(byte[], ShaderStages, string?)"/>
    public ShaderId CreateShader(byte[] code, ShaderStages stage, string? name) => new(_shaders.Add(VulkanShader.FromCode(code, stage, name)));

    /// <inheritdoc cref="VulkanGpu.CreateSampler"/>
    public SamplerId CreateSampler(in SamplerDescription description)
    {
        if (_samplerIds.TryGetValue(description, out var made))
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
            CompareEnable = description.Compare,
            CompareOp = description.Compare ? CompareOp.GreaterOrEqual : default,
        };
        _context.Api.CreateSampler(_context.Device, &info, null, out var sampler).Check();
        var id = new SamplerId(Samplers.Add(sampler));
        _samplerIds[description] = id;
        return id;
    }

    /// <inheritdoc cref="GpuDevice.CreateRenderPipeline"/>
    public PipelineId CreateRender(in RenderPipelineDescription description)
    {
        var vertex = _shaders[description.VertexShader.Value];
        VulkanShader[] shaders = description.FragmentShader.Value == 0
            ? [vertex]
            : [vertex, _shaders[description.FragmentShader.Value]];

        var (layout, setLayouts, owned, constantStages) = Groups.CreatePipelineLayout(shaders, description.Groups, description.ConstantsSize);
        var targets = description.Targets;
        Span<Format> formats = stackalloc Format[targets.Length];
        Span<PipelineColorBlendAttachmentState> blends = stackalloc PipelineColorBlendAttachmentState[targets.Length];
        VulkanStates.Fill(targets, formats, blends);
        var vertices = description.Vertices;
        Span<VertexInputBindingDescription> bindings = stackalloc VertexInputBindingDescription[vertices.Length];
        Span<VertexInputAttributeDescription> attributes = stackalloc VertexInputAttributeDescription[VulkanStates.AttributeCount(vertices)];
        VulkanStates.Fill(vertices, bindings, attributes);
        var depth = description.Depth;
        var fragment = shaders.Length > 1 ? shaders[1] : null;

        // Every state is given, so none of the factory's own choices apply; and so are the override constants,
        // which leaves a shader's defaults alone when there are none, as WebGPU does.
        var pipeline = PipelineFactory.Create(_context, new PipelineDescription
        {
            VertexShader = vertex.Name,
            FragmentShader = fragment is { Code: null } ? fragment.Name : null,
            FragmentCode = fragment is { Code: { } code } ? (code, fragment.SourceFile) : null,
            VertexCode = vertex is { Code: { } moving } ? (moving, vertex.SourceFile) : null,
            Layout = layout,
            ColorFormats = formats,
            Blends = blends,
            VertexBindings = bindings,
            VertexAttributes = attributes,
            DepthFormat = depth is { } state ? VulkanFormats.Of(state.Format) : Format.Undefined,
            CullMode = VulkanStates.Of(description.Cull),
            ViewMask = description.Views > 1 ? (1u << description.Views) - 1 : 0,
            Given = new GivenStates(description.Overrides.ToArray(), depth is { } test ? (VulkanStates.Of(test.Compare), test.Write) : null, description.Lines),
        });
        return new PipelineId(Pipelines.Add(new VulkanPipeline(pipeline, layout, setLayouts, owned, shaders, constantStages)));
    }

    /// <inheritdoc cref="GpuDevice.CreateComputePipeline"/>
    public PipelineId CreateCompute(in ComputePipelineDescription description)
    {
        var shader = _shaders[description.Shader.Value];
        if (shader.Stage != ShaderStageFlags.ComputeBit)
        {
            throw new ArgumentException($"'{shader.Name}' is not a compute shader.", nameof(description));
        }

        VulkanShader[] shaders = [shader];
        var (layout, setLayouts, owned, constantStages) = Groups.CreatePipelineLayout(shaders, description.Groups);
        var pipeline = PipelineFactory.CreateCompute(_context, shader.Name, layout);
        return new PipelineId(Pipelines.Add(new VulkanPipeline(pipeline, layout, setLayouts, owned, shaders, constantStages)));
    }

    /// <inheritdoc cref="GpuDevice.Destroy(PipelineId)"/>
    public void Destroy(PipelineId pipeline)
    {
        var entry = Pipelines[pipeline.Value];
        Pipelines.Remove(pipeline.Value);
        entry.Destroy(_context);
    }

    public void Dispose()
    {
        Groups.Dispose();
        foreach (var pipeline in Pipelines.Items)
        {
            pipeline.Destroy(_context);
        }

        foreach (var sampler in Samplers.Items)
        {
            _context.Api.DestroySampler(_context.Device, sampler, null);
        }

        Layouts.Dispose();
    }
}
