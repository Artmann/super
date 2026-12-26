using System.Runtime.Versioning;

namespace Rendition.Gpu.Web;

/// <summary>
/// The GPU layer in the browser, over the WebGPU device <c>gpu.js</c> holds. Everything the layer makes is made there
/// under the id given here; a frame's words go to the page in one call, with each bind group turned into the group made
/// for the pipeline it is drawn with. See "Bind groups on the web" in docs/design/gpu-layer.md.
/// </summary>
[SupportedOSPlatform("browser")]
internal sealed class WebGpu : GpuDevice
{
    // What the device made, by kind, and the counter every id it gives out comes from.
    private readonly (WebTextures Textures, WebBuffers Buffers, WebPipelines Pipelines, WebSamplers Samplers, Func<int> NextId) _parts;

    private WebGpu()
    {
        Abilities = new GpuAbilities(new GpuInfo(WebPageCalls.AdapterName(), GpuKind.Unknown, 0, false, GpuBackend.WebGpu) { NoWireframeReason = "WebGPU can't draw triangles as lines" },
            "WebGPU can't trace rays",
            Multiview: false, HalfFloatPairs: GpuFormat.Rgba16Float, MaterialTable: false)
        {
            // An optional feature the page asked for where the adapter has it. See "Browsers that can play it" in docs/web.md.
            LightTargetFormat = WebPageCalls.HasFeature("rg11b10ufloat-renderable") ? GpuFormat.Rg11b10Ufloat : GpuFormat.Rgba16Float,
        };
        int last = 0;
        Func<int> nextId = () => ++last;
        var samplers = new WebSamplers(nextId);
        _parts = (new WebTextures(nextId, WebPageCalls.HasFeature("texture-compression-bc")), new WebBuffers(nextId), new WebPipelines(nextId, new WebBindings(samplers.CreateShared())), samplers, nextId);
        Queue = new WebQueue(_parts.Buffers, new WebWords(_parts.Pipelines.GroupsOf, _parts.Pipelines.Resolve));
    }

    /// <summary>The device, and how to make the canvas's surface, for <see cref="RendererSurface.Canvas"/>.</summary>
    public static GpuStart Start()
    {
        var device = new WebGpu();
        return new GpuStart(device, (frames, window) => new WebSurface(device._parts.NextId(), window.Width, window.Height), WebPageCalls.MaxTextureSize());
    }

    public override TextureId CreateTexture(in TextureDescription description) => _parts.Textures.Create(description);

    public override ViewId CreateView(TextureId texture, in ViewDescription description) => _parts.Textures.CreateView(texture, description);

    public override void Destroy(TextureId texture) => _parts.Textures.Destroy(texture);

    public override void WriteTexture(TextureId texture, in TextureWrite write, ReadOnlySpan<byte> bytes) => _parts.Textures.Write(texture, write, bytes);

    public override BufferId CreateBuffer(in BufferDescription description) => _parts.Buffers.Create(description);

    public override void WriteBuffer(BufferId buffer, long offset, ReadOnlySpan<byte> bytes) => _parts.Buffers.Write(buffer, offset, bytes);

    public override void Destroy(BufferId buffer) => _parts.Buffers.Destroy(buffer);

    public override Span<byte> Mapped(BufferId buffer) => _parts.Buffers.Mapped(buffer);

    public override void MarkWritten(BufferId buffer, long offset, long length) => _parts.Buffers.MarkWritten(buffer, offset, length);

    public override bool Read(BufferId buffer, Span<byte> bytes) => _parts.Buffers.Read(buffer, bytes);

    public override SamplerId CreateSampler(in SamplerDescription description) => _parts.Samplers.Create(description);

    public override ShaderId CreateShader(string name) => _parts.Pipelines.CreateShader(name);

    public override ShaderId CreateShader(byte[] code, ShaderStages stage, string? name = null) => _parts.Pipelines.CreateShader(stage, name);

    public override PipelineId CreateRenderPipeline(in RenderPipelineDescription description) => _parts.Pipelines.CreateRender(description);

    public override PipelineId CreateComputePipeline(in ComputePipelineDescription description) => _parts.Pipelines.CreateCompute(description);

    public override BindGroupId CreateBindGroup(PipelineId pipeline, int group, ReadOnlySpan<Bind> binds) => _parts.Pipelines.Keep(binds);

    // A layout on the web is made from the shaders of each pipeline, so the layer's own is only an id.
    public override GroupLayoutId CreateGroupLayout(ReadOnlySpan<GroupEntry> entries) => new(_parts.NextId());

    public override BindGroupId CreateBindGroup(GroupLayoutId layout, ReadOnlySpan<Bind> binds) => _parts.Pipelines.Keep(binds);

    public override void Destroy(GroupLayoutId layout)
    {
    }

    // Timing a pass needs WebGPU's timestamp-query, which the page doesn't ask for.
    public override QuerySetId CreateQuerySet(int count) => default;

    public override bool Read(QuerySetId set, Span<ulong> nanoseconds) => false;

    public override void Destroy(QuerySetId set)
    {
    }

    public override void Destroy(PipelineId pipeline) => _parts.Pipelines.Destroy(pipeline);

    public override void Destroy(BindGroupId bindGroup) => _parts.Pipelines.Destroy(bindGroup);

    public override void Dispose()
    {
    }
}
