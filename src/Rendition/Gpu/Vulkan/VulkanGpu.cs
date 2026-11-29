using Rendition.Vulkan;
using Silk.NET.Vulkan;

namespace Rendition.Gpu.Vulkan;

/// <summary>
/// The GPU layer on Vulkan. Until every pass has moved to the layer, passes that have and passes that haven't share
/// a frame: <see cref="Bridge"/> lets a layer pass use what an old pass made, an old pass use what the layer made, and
/// records a layer pass into the frame's command buffer.
/// </summary>
internal sealed class VulkanGpu : GpuDevice
{
    private readonly VulkanPipelines _made;

    // The textures and buffers the layer made, which go into the tables of what was adopted from outside it, so bind
    // groups and the player find both by id; and its query sets.
    private readonly (VulkanImages Images, VulkanBuffers Buffers, VulkanQuerySets Queries) _memory;

    public VulkanGpu(VulkanContext context)
    {
        (IdTable<AdoptedView> Views, IdTable<AdoptedBuffer> Buffers) adopted = (new(), new());
        _made = new VulkanPipelines(context, adopted);
        _memory = (new VulkanImages(context, adopted.Views), new VulkanBuffers(context, adopted.Buffers), new VulkanQuerySets(context));
        var player = new VulkanPlayer(context.Api, adopted, _made.Pipelines, (_made.Groups, _memory.Queries));
        Bridge = new VulkanBridge(adopted, _made.Groups, _made.Pipelines, (_memory.Images, _memory.Buffers), player);
    }

    public override TextureId CreateTexture(in TextureDescription description) => _memory.Images.Create(description);

    public override ViewId CreateView(TextureId texture, in ViewDescription description) => _memory.Images.CreateView(texture, description);

    public override void Destroy(TextureId texture) => _memory.Images.Destroy(texture);

    public override void WriteTexture(TextureId texture, in TextureWrite write, ReadOnlySpan<byte> bytes) => _memory.Images.Write(texture, write, bytes);

    public override BufferId CreateBuffer(in BufferDescription description) => _memory.Buffers.Create(description);

    public override void WriteBuffer(BufferId buffer, long offset, ReadOnlySpan<byte> bytes) => _memory.Buffers.Write(buffer, offset, bytes);

    public override void Destroy(BufferId buffer) => _memory.Buffers.Destroy(buffer);

    public override Span<byte> Mapped(BufferId buffer) => _memory.Buffers.Mapped.Span(buffer);

    public override void MarkWritten(BufferId buffer, long offset, long length) => _memory.Buffers.Mapped.Mark(buffer, offset, length);

    /// <summary>What lets code that isn't on the layer yet use it, and the layer use what that code made.</summary>
    public VulkanBridge Bridge { get; }

    /// <summary>A sampler as <paramref name="description"/> says: the same one for the same description, which lives as long as the device.</summary>
    public override SamplerId CreateSampler(in SamplerDescription description) => _made.CreateSampler(description);

    public override ShaderId CreateShader(string name) => _made.CreateShader(name);

    public override PipelineId CreateRenderPipeline(in RenderPipelineDescription description) => _made.CreateRender(description, []);

    /// <summary>
    /// A pipeline that uses <paramref name="borrowed"/>'s layout for each group it holds one for, so a set made outside
    /// the layer with that layout can be bound through <see cref="VulkanBridge.Adopt(DescriptorSet)"/>. A default entry leaves the
    /// group to be laid out from the shaders.
    /// </summary>
    public PipelineId CreateRenderPipeline(in RenderPipelineDescription description, ReadOnlySpan<DescriptorSetLayout> borrowed) =>
        _made.CreateRender(description, borrowed);

    public override PipelineId CreateComputePipeline(in ComputePipelineDescription description) => _made.CreateCompute(description, []);

    /// <summary>
    /// A compute pipeline that borrows set layouts as
    /// <see cref="CreateRenderPipeline(in RenderPipelineDescription, ReadOnlySpan{DescriptorSetLayout})"/> does.
    /// </summary>
    public PipelineId CreateComputePipeline(in ComputePipelineDescription description, ReadOnlySpan<DescriptorSetLayout> borrowed) =>
        _made.CreateCompute(description, borrowed);

    public override BindGroupId CreateBindGroup(PipelineId pipeline, int group, ReadOnlySpan<Bind> binds) =>
        _made.Groups.Create(_made.Pipelines[pipeline.Value], group, binds);

    public override void Destroy(PipelineId pipeline) => _made.Destroy(pipeline);

    public override void Destroy(BindGroupId bindGroup) => _made.Groups.Destroy(bindGroup);

    public override QuerySetId CreateQuerySet(int count) => _memory.Queries.Create(count);

    public override bool ReadQuerySet(QuerySetId set, Span<ulong> nanoseconds) => _memory.Queries.Read(set, nanoseconds);

    public override void Destroy(QuerySetId set) => _memory.Queries.Destroy(set);

    public override void Dispose()
    {
        _memory.Queries.Dispose();
        _memory.Images.Dispose();
        _memory.Buffers.Dispose();
        _made.Dispose();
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
