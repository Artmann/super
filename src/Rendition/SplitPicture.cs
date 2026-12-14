using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// The second camera of a <see cref="SplitSettings"/>, kept as a picture camera whose picture is as big as the window's
/// and has no texture of its own: the frame's finish reads it from the held picture. It is made when a frame first
/// shows a split, again when the window changes size, and let go of once a frame shows none.
/// </summary>
internal sealed class SplitPicture(SceneStores stores, SceneLighting lights)
{
    private PictureCameraState? _state;

    /// <summary>The second camera's picture, while a split is shown.</summary>
    public PictureCameraState? State => _state;

    /// <summary>
    /// The picture for a window this big, made again when it was another size. Waits for the GPU when it makes or frees
    /// one.
    /// </summary>
    public PictureCameraState Keep(GpuExtent size, (GpuTimer Timer, FinishPass Finish) passes)
    {
        if (_state is { } kept && kept.View.GBuffer.Extent.Width == size.Width && kept.View.GBuffer.Extent.Height == size.Height)
        {
            return kept;
        }

        Release();
        _state = new PictureCameraState(stores, lights, passes, size, output: null);
        return _state;
    }

    /// <summary>
    /// The camera that draws the split's picture: the split's matrices, the frame's layers and its finish with nothing
    /// the window's finish pass does over both halves again: no vignette, grain, screen effects or sharpening.
    /// </summary>
    public static PictureCamera CameraOf(in FrameView view, in SplitSettings split) =>
        new(default, split.View, split.Projection, split.CameraPosition)
        {
            Layers = view.Extras.CameraLayers,
            Finish = new PictureFinish { Post = view.Picture.Post with { Vignette = 0f, Grain = 0f, Sharpen = 0f, Screen = default }, Paint = view.Picture.Paint },
        };

    /// <summary>Frees the picture, if there is one. Waits for the GPU, which still reads its targets.</summary>
    public void Release()
    {
        if (_state is null)
        {
            return;
        }

        stores.Gpu.Queue.WaitIdle();
        _state.Dispose();
        _state = null;
    }

    /// <summary>Points the picture's stages at the shadow maps and the clouds again. While the GPU is idle.</summary>
    public void WriteSets() => _state?.WriteSets(lights);
}
