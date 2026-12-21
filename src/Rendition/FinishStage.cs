using System.Numerics;
using Rendition.Gpu;
using Rendition.Passes;
using Rendition.Vulkan;
using GpuSurface = Rendition.Gpu.GpuSurface;

namespace Rendition;

/// <summary>
/// Draws the picture into the window's image at the window's size, with the transition and the overlay over it. The
/// surface readies the image and copies it out for a capture.
/// </summary>
internal sealed class FinishStage
{
    private readonly FrameRing _ring;
    private readonly GpuTimer _timer;
    private readonly FinishPass _finishPass;
    private readonly OverlayPass _overlayPass;
    private readonly SceneMarks _marks;
    private readonly GpuDevice _gpu;

    public FinishStage(
        GpuDevice device, DescriptorKit kit, FrameRing ring, GpuTimer timer, (GpuFormat Format, ResourceTable Resources) window)
    {
        _ring = ring;
        _timer = timer;
        _finishPass = new FinishPass(device, kit, (window.Format, window.Resources));
        _gpu = device;
        _overlayPass = new OverlayPass(device, window.Format, window.Resources, FrameRing.Count);
        _marks = new SceneMarks(device, window.Format, FrameRing.Count);
    }

    /// <summary>Uploads the frame's overlay quads, and returns how many it draws: none before an atlas is set.</summary>
    public int UploadOverlay(ReadOnlySpan<OverlayQuad> quads) => _overlayPass.Upload(_ring.Index, quads);

    /// <summary>
    /// Uploads the frame's grid overlays and debug lines, with the camera they're seen through, and after them the
    /// <paramref name="outlines"/> of what the view left out for being hidden.
    /// </summary>
    public void UploadMarks(in FrameView view, ReadOnlySpan<LineDraw> outlines) => _marks.Upload(_ring.Index, view, outlines);

    /// <summary>The anti-aliasing shift the frame's scene is drawn with, which the grid overlays take out of its depth.</summary>
    public void SetDepthShift(Vector2 shift) => _marks.SetDepthShift(shift);

    /// <summary>Checks and packs the frame's grid overlays, throwing before anything is recorded if one can't be drawn.</summary>
    public void PrepareGridOverlays(in FrameView view) => _marks.Prepare(view);

    /// <summary>
    /// Replaces the image that the overlay's quads read from, without waiting for the GPU. An old one that can't be
    /// written over goes into <paramref name="retired"/>. See <see cref="OverlayPass.SetAtlas"/>.
    /// </summary>
    public void SetOverlayAtlas(TextureData data, RetiredSlot retired) => _overlayPass.SetAtlas(data, retired);

    /// <summary>Points the finish pass at the targets' finished picture and the held one.</summary>
    public void WriteSet(GBuffer targets)
    {
        _finishPass.SetSources(targets.Picture.Ldr.Id, targets.Picture.Held.Id);
        _marks.SetDepth(targets.Depth.Id);
    }

    /// <summary>
    /// Draws the picture into the surface's acquired image at the window's size, with the transition and the overlay
    /// over it, and leaves the image to present, copied first when a capture was asked for.
    /// </summary>
    public void Record(
        CommandList list, BindGroupId frameSet, (GpuSurface Surface, ViewId Image) window,
        (GBuffer Targets, TransitionConstants Transition) picture, int overlayQuads)
    {
        var (surface, image) = window;
        var extent = picture.Targets.Picture.Display;
        surface.Begin(list);

        // From here on the picture is the window's size, which the scene may not be.
        var size = surface.Extent;
        var transition = picture.Transition;
        transition.Style.Z = extent.Width != size.Width || extent.Height != size.Height ? 1f : 0f;
        // The split line's width in pixels, as half its width across the picture.
        transition.Split.Y = transition.Split.Y / 2f / Math.Max(size.Width, 1u);
        // The resources' textures are there for the screen effects' paper.
        _finishPass.Record(list, image, frameSet, transition);
        picture.Targets.Picture.LdrReady = true;
        _timer.Mark(list);

        // Timed with the overlay: all three are drawn over the finished picture, the grids under the lines.
        _marks.Record(list, image, size);
        if (overlayQuads > 0)
        {
            _overlayPass.Record(list, image, size, _ring.Index, overlayQuads);
        }

        _timer.Mark(list);
        surface.End(list);
    }

    /// <summary>The parts the window's last picture was finished with.</summary>
    internal FinishParts LastParts => _finishPass.LastParts;

    public void Dispose()
    {
        _overlayPass.Dispose();
        _marks.Dispose();
        _finishPass.Dispose();
    }
}
