using Rendition;

namespace Super;

/// <summary>
/// A recording's pictures that the GPU is still working on, oldest first. Live play adds one a frame and takes them once
/// they are read back, a couple of frames later, so no frame waits for the GPU.
/// </summary>
internal sealed class PendingPictures
{
    private readonly Queue<FrameCapture> _pictures = [];
    private FrameCapture? _newest;

    /// <summary>
    /// Adds the picture the next frame drawn copies. A frame that wasn't drawn leaves its picture to the next one, so the
    /// same picture can come again, and is kept once.
    /// </summary>
    public void Add(FrameCapture picture)
    {
        if (ReferenceEquals(picture, _newest))
        {
            return;
        }

        _newest = picture;
        _pictures.Enqueue(picture);
    }

    /// <summary>Takes the oldest picture if it has been read back, or null: a newer one never overtakes it.</summary>
    public FrameCapture? TakeReady() =>
        _pictures.TryPeek(out var oldest) && oldest.IsReady ? _pictures.Dequeue() : null;
}
