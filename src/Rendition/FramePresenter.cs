using System.Diagnostics;
using Rendition.Gpu;
using Rendition.Vulkan;

namespace Rendition;

/// <summary>
/// Takes a frame slot and the surface's image for a frame, submits what it recorded, and shows the image, configuring
/// the surface again when the window has changed.
/// </summary>
internal sealed class FramePresenter(FrameParts parts, BackgroundBakes background, RendererStats stats)
{
    /// <summary>
    /// Waits until the GPU is done with the frame slot, frees what waited on it and reads back its captures, and takes
    /// the surface's next image. False when the surface no longer fits, after configuring it: then the frame isn't drawn.
    /// </summary>
    public bool Acquire(in FrameView view, out ViewId image)
    {
        var (stores, targets) = (parts.SceneStores, parts.FrameTargets);
        long waitStart = Stopwatch.GetTimestamp();
        // Which ends the reads asked for while the frame last in this slot was recorded.
        stores.Gpu.Bridge.Frames.Wait(stores.Ring.Index);
        stores.Retired.Release(stores.Ring.Index);
        targets.Surface.Collect(stores.Ring.Index);
        background.Slicer.Timer.Measure(stores.Ring.Index, background.AutoBake);

        if (!targets.Surface.Acquire(stores.Ring.Index, out image))
        {
            targets.Resize((uint)view.Width, (uint)view.Height);
            return false;
        }

        if (stores.Settings.MeasureGpu)
        {
            stats.WaitMilliseconds = Stopwatch.GetElapsedTime(waitStart).TotalMilliseconds;
        }

        return true;
    }

    /// <summary>
    /// Reads the GPU timer's last times for the frame slot, when the GPU is measured. Returns whether this frame is timed.
    /// </summary>
    public bool Reset()
    {
        var (stores, timer) = (parts.SceneStores, parts.FrameStages.GpuTimer);
        bool timed = stores.Settings.MeasureGpu && timer.IsSupported;
        if (timed)
        {
            timer.Collect(stores.Ring.Index);
        }

        return timed;
    }

    /// <summary>
    /// Submits the frame's commands, the writes made while it was recorded first, once the surface's image is there,
    /// signalling the surface's render-finished semaphore and the frame's fence.
    /// </summary>
    public void Submit()
    {
        var (stores, surface) = (parts.SceneStores, parts.FrameTargets.Surface);
        stores.Gpu.Bridge.Frames.Submit(
            stores.Ring.Index, stores.Retired.AfterRecording.FreedOthers, (surface.ImageAvailable, surface.RenderFinished));
        stores.Ring.Submitted();
    }

    /// <summary>Shows the image once the frame is drawn, and configures the surface again when the window has changed.</summary>
    public void Present(in FrameView view)
    {
        var targets = parts.FrameTargets;
        if (!targets.Surface.Present())
        {
            targets.Resize((uint)view.Width, (uint)view.Height);
        }
    }
}
