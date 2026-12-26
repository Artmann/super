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
    // The pipelines and bind groups the layer made; the textures and buffers, which go into the tables of what was
    // adopted from outside it, so bind groups and the player find both by id; and its query sets.
    private readonly (VulkanPipelines Made, VulkanImages Images, VulkanBuffers Buffers, VulkanQuerySets Queries) _parts;

    public VulkanGpu(VulkanContext context)
    {
        var info = VulkanStartup.Describe(context) with { NoWireframeReason = context.Abilities.FillModeNonSolid ? null : "no fillModeNonSolid" };
        Abilities = new GpuAbilities(info, context.Abilities.NoTraceReason, context.Abilities.Multiview,
            context.Abilities.StorageImageExtendedFormats ? GpuFormat.Rg16Float : null, MaterialTable: true)
        {
            IndirectFirstInstance = context.Abilities.IndirectFirstInstance,
        };
        Health = new VulkanHealth(context);
        (IdTable<AdoptedView> Views, IdTable<AdoptedBuffer> Buffers) adopted = (new(), new());
        var made = new VulkanPipelines(context, adopted);
        _parts = (made, new VulkanImages(context, adopted.Views), new VulkanBuffers(context, adopted.Buffers, new StagingPool(context)), new VulkanQuerySets(context));
        var targets = new VulkanTargets(context.Api, adopted.Views, context.Abilities.Multiview);
        var player = new VulkanPlayer((context.Api, targets), adopted, _parts.Made.Pipelines, (_parts.Made.Groups, _parts.Queries),
            new VulkanCopies(context.Api, adopted.Buffers, _parts.Images, _parts.Buffers.Reads));
        Bridge = new VulkanBridge(context, adopted, _parts.Made, (_parts.Images, _parts.Buffers), player);
        Queue = new VulkanQueue(context, this);
    }

    public override TextureId CreateTexture(in TextureDescription description) =>
        _parts.Images.Create(description, description.Stored ? ImageLayout.General : null);

    public override ViewId CreateView(TextureId texture, in ViewDescription description) => _parts.Images.CreateView(texture, description);

    public override void Destroy(TextureId texture) => _parts.Images.Destroy(texture);

    public override void WriteTexture(TextureId texture, in TextureWrite write, ReadOnlySpan<byte> bytes) => _parts.Images.Write(texture, write, bytes);

    public override BufferId CreateBuffer(in BufferDescription description) => _parts.Buffers.Create(description);

    public override void WriteBuffer(BufferId buffer, long offset, ReadOnlySpan<byte> bytes) => _parts.Buffers.Write(buffer, offset, bytes);

    public override void Destroy(BufferId buffer) => _parts.Buffers.Destroy(buffer);

    public override Span<byte> Mapped(BufferId buffer) => _parts.Buffers.Mapped.Span(buffer);

    public override void MarkWritten(BufferId buffer, long offset, long length) => _parts.Buffers.Mapped.Mark(buffer, offset, length);

    public override bool Read(BufferId buffer, Span<byte> bytes) => _parts.Buffers.Read(buffer, bytes);

    /// <summary>What lets code that isn't on the layer yet use it, and the layer use what that code made.</summary>
    public VulkanBridge Bridge { get; }

    /// <summary>A sampler as <paramref name="description"/> says: the same one for the same description, which lives as long as the device.</summary>
    public override SamplerId CreateSampler(in SamplerDescription description) => _parts.Made.CreateSampler(description);

    public override ShaderId CreateShader(string name) => _parts.Made.CreateShader(name);

    public override ShaderId CreateShader(byte[] code, ShaderStages stage, string? name = null) => _parts.Made.CreateShader(code, stage, name);

    public override PipelineId CreateRenderPipeline(in RenderPipelineDescription description) => _parts.Made.CreateRender(description);

    public override PipelineId CreateComputePipeline(in ComputePipelineDescription description) => _parts.Made.CreateCompute(description);

    public override BindGroupId CreateBindGroup(PipelineId pipeline, int group, ReadOnlySpan<Bind> binds) =>
        _parts.Made.Groups.Create(_parts.Made.Pipelines[pipeline.Value], group, binds);

    public override GroupLayoutId CreateGroupLayout(ReadOnlySpan<GroupEntry> entries) => _parts.Made.Layouts.Create(entries);

    public override BindGroupId CreateBindGroup(GroupLayoutId layout, ReadOnlySpan<Bind> binds) => _parts.Made.Groups.Create(layout, binds);

    public override void Destroy(GroupLayoutId layout) => _parts.Made.Layouts.Destroy(layout);

    public override void Destroy(PipelineId pipeline) => _parts.Made.Destroy(pipeline);

    public override void Destroy(BindGroupId bindGroup) => _parts.Made.Groups.Destroy(bindGroup);

    public override QuerySetId CreateQuerySet(int count) => _parts.Queries.Create(count);

    public override bool Read(QuerySetId set, Span<ulong> nanoseconds) => _parts.Queries.Read(set, nanoseconds);

    public override void Destroy(QuerySetId set) => _parts.Queries.Destroy(set);

    public override void Dispose()
    {
        Bridge.Frames.Dispose();
        _parts.Queries.Dispose();
        _parts.Images.Dispose();
        _parts.Buffers.Dispose();
        _parts.Made.Dispose();
    }
}

/// <summary>The Vulkan format for each of the layer's formats, and the Vulkan usage for its buffer usages.</summary>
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
        [GpuFormat.Bgra8Unorm] = Format.B8G8R8A8Unorm,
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

    /// <summary>The Vulkan usage for a buffer's layer usages; CpuWrites and CpuReads pick its memory instead.</summary>
    public static BufferUsageFlags UsageOf(BufferUsage usage)
    {
        var flags = BufferUsageFlags.None;
        foreach (var (layer, vulkan) in Usages)
        {
            if (usage.HasFlag(layer))
            {
                flags |= vulkan;
            }
        }

        return flags;
    }

    private static readonly (BufferUsage Layer, BufferUsageFlags Vulkan)[] Usages =
    [
        (BufferUsage.Vertex, BufferUsageFlags.VertexBufferBit),
        (BufferUsage.Index, BufferUsageFlags.IndexBufferBit),
        (BufferUsage.Uniform, BufferUsageFlags.UniformBufferBit),
        (BufferUsage.Storage, BufferUsageFlags.StorageBufferBit),
        (BufferUsage.Indirect, BufferUsageFlags.IndirectBufferBit),
        (BufferUsage.CopySource, BufferUsageFlags.TransferSrcBit),
        (BufferUsage.CopyDestination, BufferUsageFlags.TransferDstBit),
    ];
}
