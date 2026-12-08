using System.Runtime.Versioning;

namespace Rendition.Gpu.Web;

/// <summary>
/// The page's canvas, as WebGPU's canvas context shows it. Its image each frame is the one view the page names for the
/// canvas's current texture. A capture is copied at the end of the frame that drew it and read once its map is done,
/// on a later frame.
/// </summary>
[SupportedOSPlatform("browser")]
internal sealed class WebSurface : GpuSurface
{
    private readonly ViewId _canvas;
    private readonly List<(FrameCapture Capture, int Width, int Height)> _pending = [];
    private int _width;
    private int _height;
    private int _frame;

    public WebSurface(int view, int width, int height)
    {
        _canvas = new ViewId(view);
        WebPageCalls.UseCanvas(view);
        Configure(width, height, vsync: true, exclusive: false);
    }

    // The canvas is configured as bgra8unorm and drawn through a bgra8unorm-srgb view, as the swapchain is on Vulkan.
    public override GpuFormat Format => GpuFormat.Bgra8UnormSrgb;

    public override int Width => _width;

    public override int Height => _height;

    /// <summary>Whether the frame being ended copies the canvas for a capture.</summary>
    public bool Capturing { get; private set; }

    // The browser shows a canvas at the display's rate, so vsync is always on, and the page owns fullscreen.
    public override void Configure(int width, int height, bool vsync, bool exclusive)
    {
        (_width, _height) = (Math.Max(width, 1), Math.Max(height, 1));
        WebPageCalls.Configure(_width, _height);
    }

    public override bool Acquire(int frame, out ViewId image)
    {
        (Capturing, _frame) = (false, frame);
        image = _canvas;
        return true;
    }

    public override void Begin(CommandList list)
    {
    }

    public override void End(CommandList list)
    {
        if (Requested is not null)
        {
            _pending.Add((TakeRequested(_frame), _width, _height));
            Capturing = true;
        }
    }

    // The page shows the canvas once the frame's work is submitted.
    public override bool Present() => true;

    public override void Collect(int frame)
    {
        while (_pending.Count > 0)
        {
            var (capture, width, height) = _pending[0];
            var pixels = new byte[width * height * 4];
            if (!WebPageCalls.TakeCapture(pixels))
            {
                return;
            }

            capture.Complete(pixels, width, height);
            _pending.RemoveAt(0);
        }
    }

    public override void Dispose()
    {
    }
}
