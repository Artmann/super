using Rendition.Gpu;
using Rendition.Vulkan;

namespace Rendition.Passes;

/// <summary>
/// Smears what moves along its motion, as a camera's open shutter does. It finds the longest streak in each 8x8 block
/// of the scene, then in each tile, then gathers each pixel along the longest streak round it into a layer the
/// picture's size, and copies that back over the picture.
/// </summary>
internal sealed unsafe class MotionBlurPass : IDisposable
{
    private readonly GpuDevice _gpu;
    private readonly MotionBlurSets _sets;
    private readonly FullscreenPass _reducePass;
    private readonly FullscreenPass _tilesPass;
    private readonly FullscreenPass _gatherPass;
    private readonly FullscreenPass _applyPass;

    // Made the first time a frame draws motion blur, so a game with it off never spends the memory. Null until then,
    // and again after a resize.
    private MotionBlurLayers? _layers;
    private (GpuExtent Scene, GpuExtent Display) _sizes;
    private MotionBlurReads _reads;

    // The blur this frame asks for, or none when it draws no motion blur.
    private MotionBlurConstants? _taken;

    public MotionBlurPass(GpuDevice device, GroupLayoutId frameSetLayout)
    {
        _gpu = device;
        _sets = new MotionBlurSets(device);
        // Group 0 is the frame's set, lent by the pass that fills it; group 1 is laid out from each shader.
        ReadOnlySpan<GroupLayoutId> layouts = [frameSetLayout, default];
        ReadOnlySpan<GpuFormat> streaks = [GBuffer.MotionFormat];
        ReadOnlySpan<GpuFormat> hdr = [GBuffer.HdrFormat];
        _reducePass = new FullscreenPass(device, "motion_blur_reduce.frag", streaks, layouts: layouts);
        _tilesPass = new FullscreenPass(device, "motion_blur_tiles.frag", streaks, layouts: layouts);
        _gatherPass = new FullscreenPass(device, "motion_blur_gather.frag", hdr, layouts: layouts);
        _applyPass = new FullscreenPass(device, "motion_blur_apply.frag", hdr, layouts: layouts);
    }

    /// <summary>
    /// Sizes the layers for scene targets <paramref name="scene"/> in size and a picture <paramref name="display"/> in
    /// size, and points the passes at what they read. The layers are made by the first <see cref="Record"/> after, so
    /// frames still in flight must have finished.
    /// </summary>
    public void SetTargets(in MotionBlurReads reads, GpuExtent scene, GpuExtent display)
    {
        DestroyLayers();
        _sizes = (scene, display);
        _reads = reads;
    }

    /// <summary>Reads a different picture from the next frame on. Frames still in flight must have finished.</summary>
    public void SetSource(in MotionBlurReads reads)
    {
        _reads = reads;
        if (_layers is not null)
        {
            WriteSets(_layers);
        }
    }

    /// <summary>Takes the blur a frame asks for, or none when motion blur is left out or turned off.</summary>
    public void Take(in PostSettings post, RenderEffects off, GpuExtent scene) =>
        _taken = MotionBlurConstants.For(post, off, (int)scene.Width, (int)scene.Height);

    /// <summary>
    /// Blurs <paramref name="target"/>, the picture the reads name, in place, by the blur <see cref="Take"/> took, or
    /// leaves it alone without one. It must be ready to sample, and is left ready to sample again.
    /// </summary>
    public void Record(CommandList list, BindGroupId frameSet, RenderTarget target)
    {
        if (_taken is not { } blur)
        {
            return;
        }

        if (_layers is null)
        {
            // The first frame to draw motion blur since start or a resize. Nothing has used the groups yet, so they
            // can be made while recording.
            _layers = new MotionBlurLayers(_gpu, _sizes.Scene, _sizes.Display);
            WriteSets(_layers);
        }

        var layers = _layers;
        var bytes = new ReadOnlySpan<byte>(&blur, (int)MotionBlurConstants.Size);
        var frame = frameSet;

        _reducePass.Record(list, [Draw(layers.Blocks)], [frame, _sets.Reduce.Id], bytes);
        _tilesPass.Record(list, [Draw(layers.Tiles)], [frame, _sets.Tiles.Id], bytes);
        _gatherPass.Record(list, [Draw(layers.Blurred)], [frame, _sets.Gather.Id], bytes);
        _applyPass.Record(list, [Draw(target)], [frame, _sets.Apply.Id], default);
    }

    public void Dispose()
    {
        DestroyLayers();
        _applyPass.Dispose();
        _gatherPass.Dispose();
        _tilesPass.Dispose();
        _reducePass.Dispose();
        _sets.Dispose();
    }

    // Every pass writes every pixel, so none keeps what was there.
    private static ColorTarget Draw(RenderTarget target) => new(target.Id, LoadOp.DontCare, default);

    private void WriteSets(MotionBlurLayers layers) =>
        _sets.Write(_reads, layers, (_reducePass.Pipeline, _tilesPass.Pipeline, _gatherPass.Pipeline, _applyPass.Pipeline));

    private void DestroyLayers()
    {
        _layers?.Dispose();
        _layers = null;
    }
}
