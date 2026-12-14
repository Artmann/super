using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// The second camera of a <see cref="SplitSettings"/>, kept as a picture camera whose picture is as big as the scene the
/// frame draws and has no texture of its own: it is finished into the window's held picture, which the frame's finish
/// reads. It is made when a frame first shows a split, again when the scene changes size, and let go of once a frame
/// shows none. Its exposure starts from the frame's own, so the picture doesn't adapt from nothing as the split opens.
/// </summary>
internal sealed class SplitPicture(SceneStores stores, SceneLighting lights)
{
    private PictureCameraState? _state;
    // The window's post stage until the picture's exposure has started from it, and the meter to copy from once it has.
    private PostStage? _seedFrom;
    private ExposureMeter? _seedCopy;

    /// <summary>The second camera's picture, while a split is shown.</summary>
    public PictureCameraState? State => _state;

    /// <summary>
    /// The picture for a scene this big, made again when it was another size, with its exposure starting from
    /// <paramref name="main"/>'s. Waits for the GPU when it makes or frees one.
    /// </summary>
    public PictureCameraState Keep(GpuExtent size, (GpuTimer Timer, FinishPass Finish) passes, PostStage main)
    {
        if (_state is { } kept && kept.View.GBuffer.Extent.Width == size.Width && kept.View.GBuffer.Extent.Height == size.Height)
        {
            return kept;
        }

        Release();
        _state = new PictureCameraState(stores, lights, passes, size, output: null);
        _seedFrom = main;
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

    /// <summary>
    /// Starts the picture's exposure from the window's when it has just been made, once. Just before the frame is
    /// recorded, with the frame as the picture's camera sees it.
    /// </summary>
    public void SeedExposure(in FrameView seen, RenderEffects off)
    {
        if (_seedFrom is { } main && _state is { } picture)
        {
            _seedFrom = null;
            _seedCopy = picture.View.Stages.PostStage.SeedExposure(main, seen, off) ? main.Meter : null;
        }
    }

    /// <summary>Copies the window's adapted exposure into the picture's meter, if it was seeded. Between passes, before the picture's post stage.</summary>
    public void RecordSeed(CommandList list)
    {
        if (_seedCopy is { } from && _state is { } picture)
        {
            picture.View.Stages.PostStage.Meter.CopyExposureFrom(list, from);
            _seedCopy = null;
        }
    }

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
        _seedFrom = null;
        _seedCopy = null;
    }

    /// <summary>Points the picture's stages at the shadow maps and the clouds again. While the GPU is idle.</summary>
    public void WriteSets() => _state?.WriteSets(lights);
}
