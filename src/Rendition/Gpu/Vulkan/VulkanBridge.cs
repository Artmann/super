using Rendition.Vulkan;
using Silk.NET.Vulkan;

namespace Rendition.Gpu.Vulkan;

/// <summary>
/// What joins the layer to code that isn't on it yet, until every pass has moved: ids for views, buffers, descriptor
/// sets and pipelines made outside the layer, the Vulkan handles behind the layer's own ids for code that only runs
/// on Vulkan, such as baking, tracing and FSR, and playing a command list into a frame's command buffer.
/// </summary>
internal sealed class VulkanBridge(
    VulkanContext context,
    (IdTable<AdoptedView> Views, IdTable<AdoptedBuffer> Buffers) adopted,
    VulkanPipelines made,
    (VulkanImages Images, VulkanBuffers Buffers) memory,
    VulkanPlayer player)
{
    /// <summary>The frames in flight: their command buffers, their fences and their submits.</summary>
    public VulkanFrames Frames => field ??= new VulkanFrames(context, this);

    /// <summary>
    /// A texture that rests in <paramref name="rests"/> rather than where its usage says, because code that isn't on
    /// the layer yet moves it, such as the probe cubes, which compute blurs in place. It is moved there when it is made.
    /// </summary>
    public TextureId CreateTexture(in TextureDescription description, ImageLayout rests) => memory.Images.Create(description, rests);

    /// <summary>
    /// A texture with no storage usage that still rests in the general layout, where storage textures rest, so code that
    /// binds it with <see cref="GroupImageUse.Stored"/> finds it there whether this GPU can write it or not.
    /// </summary>
    public TextureId CreateStored(in TextureDescription description) => memory.Images.Create(description, ImageLayout.General);

    /// <summary>The image the layer made for <paramref name="texture"/>, for code that isn't on the layer yet, such as baking.</summary>
    public Image ImageOf(TextureId texture) => memory.Images.TextureOf(texture).Image;

    /// <summary>The Vulkan view behind <paramref name="view"/>, made by the layer or adopted, for code that isn't on the layer yet.</summary>
    public ImageView HandleOf(ViewId view) => adopted.Views[view.Value].View;

    /// <summary>The Vulkan set behind <paramref name="group"/>, for passes that still bind sets themselves.</summary>
    public DescriptorSet HandleOf(BindGroupId group) => made.Groups[group];

    /// <summary>
    /// An image view made outside the layer, such as a render target. Its image must rest in
    /// <see cref="ImageLayout.ShaderReadOnlyOptimal"/> between passes, as the layer leaves it. A view only shaders read
    /// can leave out its image and size; drawing to it throws.
    /// </summary>
    public ViewId Adopt(ImageView view, Image image = default, GpuExtent extent = default) =>
        new(adopted.Views.Add(new AdoptedView(view, image, extent)));

    /// <summary>
    /// A view that rests somewhere else, as its flags say: read-only depth, the window's image, or a storage image;
    /// see <see cref="AdoptedView"/>.
    /// </summary>
    public ViewId Adopt(in AdoptedView view) => new(adopted.Views.Add(view));

    /// <summary>Lets go of an adopted view, whose image stays its maker's to destroy.</summary>
    public void Release(ViewId view) => adopted.Views.Remove(view.Value);

    /// <summary>A buffer made outside the layer, <paramref name="size"/> bytes long, for bind groups and <see cref="CommandList.ClearBuffer"/>.</summary>
    public BufferId Adopt(Silk.NET.Vulkan.Buffer buffer, long size) => new(adopted.Buffers.Add(new AdoptedBuffer(buffer, size)));

    /// <summary>Lets go of an adopted buffer, which stays its maker's to destroy.</summary>
    public void Release(BufferId buffer) => adopted.Buffers.Remove(buffer.Value);

    /// <inheritdoc cref="VulkanBindGroups.Adopt"/>
    public BindGroupId Adopt(DescriptorSet set) => made.Groups.Adopt(set);

    /// <inheritdoc cref="VulkanGroupLayouts.Adopt"/>
    public GroupLayoutId Adopt(DescriptorSetLayout layout) => made.Layouts.Adopt(layout);

    /// <summary>The set layout behind <paramref name="layout"/>, for sets and pipelines made outside the layer that share it.</summary>
    public DescriptorSetLayout SetLayoutOf(GroupLayoutId layout) => made.Layouts[layout].Layout;

    /// <summary>The Vulkan sampler behind <paramref name="sampler"/>, for descriptors written outside the layer.</summary>
    public Sampler HandleOf(SamplerId sampler) => made.Samplers[sampler.Value];

    /// <summary>
    /// A graphics pipeline the renderer built itself, such as a scene pass's from a surface shader's code or a
    /// multiview capture's, for command lists to draw with. The layer takes the pipeline and destroys it with
    /// <see cref="GpuDevice.Destroy(PipelineId)"/>; <paramref name="layout"/> and <paramref name="setLayouts"/> stay lent.
    /// Constants go to <paramref name="constantStages"/> from offset 0, and live reload still swaps the pipeline under the id.
    /// </summary>
    public PipelineId Adopt(LivePipeline pipeline, PipelineLayout layout, DescriptorSetLayout[] setLayouts, ShaderStageFlags constantStages) =>
        new(made.Pipelines.Add(new VulkanPipeline(pipeline, layout, setLayouts, new bool[setLayouts.Length], [], constantStages) { LayoutLent = true }));

    /// <summary>
    /// The Vulkan pipeline <paramref name="pipeline"/> is now, which changes when its shaders are reloaded live, for a
    /// pass that bakes only when what it bakes with changes.
    /// </summary>
    public Pipeline Current(PipelineId pipeline) => made.Pipelines[pipeline.Value].Pipeline.Handle;

    /// <summary>
    /// A buffer with <paramref name="extra"/> usage the layer has no word for, such as being read by an acceleration
    /// structure build. It goes once tracing is on the layer, or stays Vulkan-only.
    /// </summary>
    public BufferId CreateBuffer(in BufferDescription description, BufferUsageFlags extra) => memory.Buffers.Create(description, extra);

    /// <summary>The Vulkan buffer the layer made for <paramref name="buffer"/>, for code that only runs on Vulkan, such as tracing.</summary>
    public GpuBuffer BufferOf(BufferId buffer) => memory.Buffers.BufferOf(buffer);

    /// <summary>Whether a <see cref="GpuDevice.WriteBuffer"/> into <paramref name="buffer"/> waits for the next recording.</summary>
    public bool Writing(BufferId buffer) => memory.Buffers.Writing(buffer);

    /// <summary>
    /// Records every waiting <see cref="GpuDevice.WriteBuffer"/> and <see cref="GpuDevice.WriteTexture"/>, and the first
    /// moves of textures made since, into <paramref name="cmd"/> ahead of what reads them, and hands their staging
    /// buffers to <paramref name="retire"/>, which disposes them once the command buffer has run. Each frame records them
    /// into the writes command buffer <see cref="VulkanFrames"/> submits just ahead of the frame, as it begins and again once it is
    /// recorded, so a write made while a frame is recorded lands before that frame runs, as in WebGPU.
    /// </summary>
    public void RecordWrites(CommandBuffer cmd, List<IDisposable> retire)
    {
        memory.Buffers.Record(cmd, retire);
        memory.Images.Writes.Record(cmd, retire);
    }

    /// <summary>
    /// Runs every waiting write now and waits for it, for a texture filled before anything else is recorded. Only between
    /// frames: a texture placed by the frame being recorded counts as placed before that frame runs.
    /// </summary>
    public void FlushWrites()
    {
        memory.Buffers.Flush();
        memory.Images.Writes.Flush();
    }

    /// <summary>How many writes, and first moves of textures made only for writes, wait for the next recording.</summary>
    public int WaitingWrites => memory.Buffers.Count + memory.Images.Writes.Count;

    /// <summary>
    /// Drops the writes waiting for <paramref name="texture"/>, which nothing will sample again but which is destroyed
    /// only once the frames in flight are done, so the next frame must not copy into it. WebGPU needs no such call, as a
    /// texture destroyed there outlives the work that uses it.
    /// </summary>
    public void DropWrites(TextureId texture) => memory.Images.Writes.Drop(memory.Images.TextureOf(texture));

    /// <summary>Drops the writes waiting for <paramref name="buffer"/>, for the same reason as <see cref="DropWrites(TextureId)"/>, such as a destroyed mesh's.</summary>
    public void DropWrites(BufferId buffer) => memory.Buffers.Drop(buffer);

    /// <summary>
    /// Says a frame was just submitted into <paramref name="slot"/> of the ring with <paramref name="fence"/>, so the
    /// reads asked for while it was recorded end once the fence is signalled, or <see cref="Finished"/> says that slot is done.
    /// </summary>
    public void Submitted(int slot, Fence fence) => memory.Buffers.Reads.Submitted(slot, fence);

    /// <summary>Says the frame last submitted into <paramref name="slot"/> has run, once its fence has been waited for, which ends its reads.</summary>
    public void Finished(int slot) => memory.Buffers.Reads.Finished(slot);

    /// <summary>
    /// Waits for the GPU to finish everything and ends every read, for a read asked for outside the frames, such as
    /// one-off work submitted like a frame. Only between frames.
    /// </summary>
    public void FinishReads() => memory.Buffers.FinishReads();

    /// <summary>Records <paramref name="commands"/> into <paramref name="into"/>, which the caller submits.</summary>
    public void Play(CommandList commands, CommandBuffer into) => player.Play(commands, into);
}
