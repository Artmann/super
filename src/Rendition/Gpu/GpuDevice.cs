namespace Rendition.Gpu;

/// <summary>
/// The GPU as the renderer's passes see it, shaped like WebGPU so a browser backend can stand in for Vulkan.
/// Everything it makes is an id; drawing is recorded into a <see cref="CommandList"/>. See "GPU layer" in
/// docs/design/gpu-layer.md.
/// </summary>
internal abstract class GpuDevice : IDisposable
{
    /// <summary>Which GPU this device runs on, and what it can do that another backend might not. Set by the backend's constructor.</summary>
    public GpuAbilities Abilities { get; protected init; }

    /// <summary>Where frames and one-off work are submitted. Set by the backend's constructor.</summary>
    public GpuQueue Queue { get; protected init; } = null!;

    /// <summary>The validation messages and memory the backend counts, or zeros where it can't tell.</summary>
    public GpuHealth Health { get; protected init; } = GpuHealth.None;

    /// <summary>A texture as <paramref name="description"/> says, ready to be sampled or drawn to through its views.</summary>
    public abstract TextureId CreateTexture(in TextureDescription description);

    /// <summary>A view of some of <paramref name="texture"/>'s mips and layers, which lives until the texture is destroyed.</summary>
    public abstract ViewId CreateView(TextureId texture, in ViewDescription description);

    /// <summary>Destroys the texture and every view of it, at once: wait for the frames that used it first. A write still waiting is dropped.</summary>
    public abstract void Destroy(TextureId texture);

    /// <summary>
    /// Copies <paramref name="bytes"/> into the rows <paramref name="write"/> picks, as WebGPU's <c>queue.writeTexture</c>
    /// does: the bytes are taken at once, and the copy lands before the next work submitted, so nothing waits for the
    /// GPU. The texture must be made with <see cref="TextureUsage.CopyDestination"/>; see <see cref="TextureWrite.RowsIn"/>
    /// for what else throws.
    /// </summary>
    public abstract void WriteTexture(TextureId texture, in TextureWrite write, ReadOnlySpan<byte> bytes);

    /// <summary>A buffer as <paramref name="description"/> says, in the GPU's own memory. What it holds at first is undefined.</summary>
    public abstract BufferId CreateBuffer(in BufferDescription description);

    /// <summary>
    /// Copies <paramref name="bytes"/> into the buffer from <paramref name="offset"/>, as WebGPU's <c>queue.writeBuffer</c>
    /// does: the bytes are taken at once, and the copy lands before the next work submitted, after the work before it
    /// has read the buffer, so nothing waits for the GPU. The buffer must be made with
    /// <see cref="BufferUsage.CopyDestination"/>, and the offset and length are whole 4-byte words that fit; otherwise
    /// it throws.
    /// </summary>
    public abstract void WriteBuffer(BufferId buffer, long offset, ReadOnlySpan<byte> bytes);

    /// <summary>Destroys the buffer at once: wait for the frames that used it first. A write still waiting is dropped.</summary>
    public abstract void Destroy(BufferId buffer);

    /// <summary>
    /// The bytes of a buffer made with <see cref="BufferUsage.CpuWrites"/>, which the CPU writes in place, for as long as
    /// the buffer lives. Only the bytes marked with <see cref="MarkWritten"/> are sure to reach the GPU, and the GPU must
    /// be done with the buffer before the CPU writes it again, so a frame writes only its own slot of a ring.
    /// </summary>
    public abstract Span<byte> Mapped(BufferId buffer);

    /// <summary>
    /// Marks <paramref name="length"/> bytes from <paramref name="offset"/> of a <see cref="Mapped"/> buffer as written,
    /// so they reach the GPU, as they stand then, before the next work submitted. Mark before or after writing them, as
    /// long as it is before that submit. The offset and length are whole 4-byte words that fit; otherwise it throws.
    /// </summary>
    public abstract void MarkWritten(BufferId buffer, long offset, long length);

    /// <summary>
    /// Reads back a buffer made with <see cref="BufferUsage.CpuReads"/>, without waiting. The first call asks for its
    /// bytes as they are once the frame being recorded has run, and returns false; so do the calls after it until the
    /// bytes are there. Then one returns true with the first <c>bytes.Length</c> of them in <paramref name="bytes"/>,
    /// which ends the read, and the next call asks again. Copying into the buffer in a later frame before the read ends
    /// throws, as WebGPU can't copy into a buffer it is mapping; on the web the read is a <c>mapAsync</c> after that
    /// frame's submit.
    /// </summary>
    public abstract bool Read(BufferId buffer, Span<byte> bytes);

    public abstract SamplerId CreateSampler(in SamplerDescription description);

    /// <summary>A compiled shader from the shaders folder, such as <c>tonemap.frag</c>, with the names of its bindings.</summary>
    public abstract ShaderId CreateShader(string name);

    /// <summary>
    /// A fragment shader from compiled code, such as a material's surface shader. <paramref name="name"/> is the compiled
    /// file the code came from, such as <c>terrain.frag</c>, for live shader reload to read again, when it has one.
    /// Throws for code the backend doesn't take (SPIR-V on Vulkan, DXIL on Direct3D 12) and for any other stage.
    /// </summary>
    public abstract ShaderId CreateShader(byte[] code, ShaderStages stage, string? name = null);

    public abstract PipelineId CreateRenderPipeline(in RenderPipelineDescription description);

    public abstract PipelineId CreateComputePipeline(in ComputePipelineDescription description);

    /// <summary>
    /// The resources for one group of <paramref name="pipeline"/>'s shaders. Each <see cref="Bind"/> names the binding
    /// it fills; a name the shaders lack, or one in another group, throws.
    /// </summary>
    public abstract BindGroupId CreateBindGroup(PipelineId pipeline, int group, ReadOnlySpan<Bind> binds);

    /// <summary>
    /// A group layout, as WebGPU's <c>createBindGroupLayout</c> makes, for pipelines to share through their descriptions'
    /// <c>Groups</c>, so a bind group made from it can be set in each of them.
    /// </summary>
    public abstract GroupLayoutId CreateGroupLayout(ReadOnlySpan<GroupEntry> entries);

    /// <summary>
    /// The resources for a group laid out by <paramref name="layout"/>. Each <see cref="Bind"/> names the entry it fills;
    /// a name the layout lacks throws.
    /// </summary>
    public abstract BindGroupId CreateBindGroup(GroupLayoutId layout, ReadOnlySpan<Bind> binds);

    /// <summary>Destroys the layout. The pipelines and bind groups made with it must go first.</summary>
    public abstract void Destroy(GroupLayoutId layout);

    /// <summary>
    /// <paramref name="count"/> timestamp queries for <see cref="CommandList.WriteTimestamp"/>, or none (a
    /// <see cref="QuerySetId.Value"/> of 0) when the GPU can't time both drawing and compute.
    /// </summary>
    public abstract QuerySetId CreateQuerySet(int count);

    /// <summary>
    /// The first <paramref name="nanoseconds"/>.Length queries of <paramref name="set"/> as last written, in nanoseconds
    /// from a point of the GPU's own. Wait for the work that wrote them first; false while any has never been written or
    /// isn't done.
    /// </summary>
    public abstract bool Read(QuerySetId set, Span<ulong> nanoseconds);

    public abstract void Destroy(QuerySetId set);

    public abstract void Destroy(PipelineId pipeline);

    public abstract void Destroy(BindGroupId bindGroup);

    public abstract void Dispose();
}
