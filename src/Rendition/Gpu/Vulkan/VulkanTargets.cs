using Rendition.Vulkan;
using Silk.NET.Vulkan;

namespace Rendition.Gpu.Vulkan;

/// <summary>
/// The targets of the render pass <see cref="VulkanPlayer"/> is playing. Images rest ready to be read by shaders
/// between passes, so a pass moves its targets to the attachment layouts as it begins and back as it ends.
/// </summary>
internal sealed unsafe class VulkanTargets(Vk api, IdTable<AdoptedView> views, bool multiview)
{
    private const int MaxTargets = 8;

    // Compute shaders read resting images too, such as the exposure meter reading the picture, so the waits on both
    // sides of a pass cover them as well as fragment shaders.
    private const PipelineStageFlags2 Readers = PipelineStageFlags2.FragmentShaderBit | PipelineStageFlags2.ComputeShaderBit;
    private const PipelineStageFlags2 DepthTests = PipelineStageFlags2.EarlyFragmentTestsBit | PipelineStageFlags2.LateFragmentTestsBit;

    // What each target covers, or nothing for a held one, so End moves back only what Begin moved.
    private readonly AdoptedView[] _colors = new AdoptedView[MaxTargets];
    private int _count;
    private AdoptedView _depth;
    private bool _depthReadOnly;

    /// <summary>Forgets the targets of a list that threw part way.</summary>
    public void Clear()
    {
        _count = 0;
        _depth = default;
    }

    /// <summary>Readies the targets <see cref="CommandList.BeginRenderPass"/> wrote and begins rendering; returns how many words it took.</summary>
    public int Begin(CommandBuffer cmd, ReadOnlySpan<int> words)
    {
        int count = words[1];
        int length = 2 + count * 6 + 4;
        if (count is < 0 or > MaxTargets || (count == 0 && words[length - 4] == 0))
        {
            throw new NotSupportedException($"A render pass takes 0 to {MaxTargets} colour targets, and depth when it has none; this one has {count}.");
        }

        // The pass covers the first target, or the depth when it has no colour, as WebGPU's default viewport does.
        var first = views[count > 0 ? words[2] : words[length - 4]];
        var extent = first.Extent.ToVulkan();
        uint viewMask = ViewMask(words, count, first.Layers);
        if (LoadsHeld(words, count))
        {
            // A held target gets no transitions, so nothing else orders this pass after the one that drew into it.
            api.MemoryBarrier(cmd, (AttachmentStages, AttachmentWrites), (AttachmentStages, AttachmentWrites | AttachmentReads));
        }

        var attachments = stackalloc RenderingAttachmentInfo[count];
        for (int i = 0; i < count; i++)
        {
            attachments[i] = Color(cmd, words.Slice(2 + i * 6, 6), i);
        }

        _count = count;
        var depth = Depth(cmd, words.Slice(length - 4, 4));
        var rendering = new RenderingInfo
        {
            SType = StructureType.RenderingInfo,
            RenderArea = new Rect2D(default, extent),
            LayerCount = 1,
            ViewMask = viewMask,
            ColorAttachmentCount = (uint)count,
            PColorAttachments = attachments,
            PDepthAttachment = depth.ImageView.Handle == 0 ? null : &depth,
        };
        api.CmdBeginRendering(cmd, &rendering);
        api.SetFullViewport(cmd, extent);
        return length;
    }

    /// <summary>Ends rendering and moves every target back to resting.</summary>
    public void End(CommandBuffer cmd)
    {
        api.CmdEndRendering(cmd);
        for (int i = 0; i < _count; i++)
        {
            if (_colors[i].Image.Handle != 0)
            {
                api.Transition(cmd, Covering(_colors[i], ImageAspectFlags.ColorBit, ImageLayout.ColorAttachmentOptimal, ImageLayout.ShaderReadOnlyOptimal),
                    (PipelineStageFlags2.ColorAttachmentOutputBit, AccessFlags2.ColorAttachmentWriteBit), (Readers, AccessFlags2.ShaderSampledReadBit));
            }
        }

        if (_depth.Image.Handle != 0)
        {
            api.Transition(cmd, Covering(_depth, ImageAspectFlags.DepthBit, DepthLayout(_depthReadOnly), ImageLayout.ShaderReadOnlyOptimal),
                (DepthTests, DepthAccess(_depthReadOnly)), (Readers, AccessFlags2.ShaderSampledReadBit));
        }

        Clear();
    }

    /// <summary>Readies the colour target that <paramref name="target"/>'s six words describe, the <paramref name="index"/>th of its pass.</summary>
    private RenderingAttachmentInfo Color(CommandBuffer cmd, ReadOnlySpan<int> target, int index)
    {
        var view = views[target[0]];
        if (view.Image.Handle == 0)
        {
            throw new InvalidOperationException($"View {target[0]} was adopted without its image, to be read, so it can't be drawn to.");
        }

        if (view.Storage)
        {
            throw new InvalidOperationException($"View {target[0]} was adopted as Storage, for compute shaders to write, so render passes can't draw to it.");
        }

        var load = (LoadOp)target[1];
        if (view.Held)
        {
            // Its caller moves it in and out, so End skips it.
            _colors[index] = default;
        }
        else
        {
            // What the target held is only kept when the pass loads it; otherwise it is thrown away, which is cheaper.
            api.Transition(cmd, Covering(view, ImageAspectFlags.ColorBit, Resting(load), ImageLayout.ColorAttachmentOptimal),
                (Readers, AccessFlags2.ShaderSampledReadBit),
                (PipelineStageFlags2.ColorAttachmentOutputBit, AccessFlags2.ColorAttachmentReadBit | AccessFlags2.ColorAttachmentWriteBit));
            _colors[index] = view;
        }

        return new RenderingAttachmentInfo
        {
            SType = StructureType.RenderingAttachmentInfo,
            ImageView = view.View,
            ImageLayout = ImageLayout.ColorAttachmentOptimal,
            LoadOp = Of(load),
            StoreOp = AttachmentStoreOp.Store,
            ClearValue = new ClearValue(new ClearColorValue(
                BitConverter.Int32BitsToSingle(target[2]), BitConverter.Int32BitsToSingle(target[3]),
                BitConverter.Int32BitsToSingle(target[4]), BitConverter.Int32BitsToSingle(target[5]))),
        };
    }

    /// <summary>
    /// Readies the depth target that <paramref name="target"/>'s four words describe (view, load, clear, read-only),
    /// moving it from resting to drawing as colour targets move, unless it is held. A zero view is no depth.
    /// </summary>
    private RenderingAttachmentInfo Depth(CommandBuffer cmd, ReadOnlySpan<int> target)
    {
        _depth = default;
        if (target[0] == 0)
        {
            return default;
        }

        var view = views[target[0]];
        var load = (LoadOp)target[1];
        _depthReadOnly = target[3] != 0;
        if (_depthReadOnly && load != LoadOp.Load)
        {
            throw new InvalidOperationException("A read-only depth target can't be cleared or thrown away, since nothing is written to it; load it.");
        }

        // Read-only depth is tested in its own layout, which shaders may sample in the same pass, and nothing is stored.
        var layout = DepthLayout(_depthReadOnly);
        if (!view.Held)
        {
            // A held view's caller moves it in and out, so End skips it.
            api.Transition(cmd, Covering(view, ImageAspectFlags.DepthBit, Resting(load), layout),
                (Readers, AccessFlags2.ShaderSampledReadBit),
                (DepthTests, DepthAccess(_depthReadOnly)));
            _depth = view;
        }

        return new RenderingAttachmentInfo
        {
            SType = StructureType.RenderingAttachmentInfo,
            ImageView = view.View,
            ImageLayout = layout,
            LoadOp = Of(load),
            StoreOp = _depthReadOnly ? AttachmentStoreOp.None : AttachmentStoreOp.Store,
            ClearValue = new ClearValue(depthStencil: new ClearDepthStencilValue(BitConverter.Int32BitsToSingle(target[2]), 0)),
        };
    }

    private const PipelineStageFlags2 AttachmentStages = PipelineStageFlags2.ColorAttachmentOutputBit | DepthTests;
    private const AccessFlags2 AttachmentWrites = AccessFlags2.ColorAttachmentWriteBit | AccessFlags2.DepthStencilAttachmentWriteBit;
    private const AccessFlags2 AttachmentReads = AccessFlags2.ColorAttachmentReadBit | AccessFlags2.DepthStencilAttachmentReadBit;

    // Whether the pass keeps what a held target holds, which a pass before it may still be writing.
    private bool LoadsHeld(ReadOnlySpan<int> words, int count)
    {
        for (int i = 0; i < count; i++)
        {
            if ((LoadOp)words[3 + i * 6] == LoadOp.Load && views[words[2 + i * 6]].Held)
            {
                return true;
            }
        }

        var depth = words.Slice(2 + count * 6, 4);
        return depth[0] != 0 && (LoadOp)depth[1] == LoadOp.Load && views[depth[0]].Held;
    }

    /// <summary>
    /// The views a pass whose targets cover <paramref name="layers"/> layers draws at once, one a layer, through
    /// multiview; none for one layer. Every target must cover as many.
    /// </summary>
    private uint ViewMask(ReadOnlySpan<int> words, int count, uint layers)
    {
        var depth = words[2 + count * 6];
        for (int i = 0; i <= count; i++)
        {
            int view = i < count ? words[2 + i * 6] : depth;
            if (view != 0 && views[view].Layers != layers)
            {
                throw new InvalidOperationException(
                    $"View {view} covers {views[view].Layers} layers and the pass's first target {layers}; every target of a pass covers as many.");
            }
        }

        if (layers == 1)
        {
            return 0;
        }

        if (!multiview)
        {
            throw new NotSupportedException(
                $"The pass's targets cover {layers} layers, which takes multiview to draw at once, and this device has none; draw a layer a pass.");
        }

        return (1u << (int)layers) - 1;
    }

    // A pass moves only the mip and layers its view covers, so it can draw one mip while sampling the one above it.
    private static ImageTransition Covering(in AdoptedView view, ImageAspectFlags aspect, ImageLayout from, ImageLayout to) =>
        new(view.Image, aspect, from, to) { BaseMip = view.Mip, BaseLayer = view.Layer, LayerCount = view.Layers };

    private static ImageLayout DepthLayout(bool readOnly) =>
        readOnly ? ImageLayout.DepthReadOnlyOptimal : ImageLayout.DepthAttachmentOptimal;

    private static AccessFlags2 DepthAccess(bool readOnly) => readOnly
        ? AccessFlags2.DepthStencilAttachmentReadBit
        : AccessFlags2.DepthStencilAttachmentReadBit | AccessFlags2.DepthStencilAttachmentWriteBit;

    /// <summary>The layout a target is moved from: resting when the pass keeps what it held, or nothing in particular.</summary>
    private static ImageLayout Resting(LoadOp load) => load == LoadOp.Load ? ImageLayout.ShaderReadOnlyOptimal : ImageLayout.Undefined;

    private static AttachmentLoadOp Of(LoadOp load) => load switch
    {
        LoadOp.Load => AttachmentLoadOp.Load,
        LoadOp.Clear => AttachmentLoadOp.Clear,
        _ => AttachmentLoadOp.DontCare,
    };
}
