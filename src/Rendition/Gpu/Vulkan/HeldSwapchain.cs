using Rendition.Vulkan;
using Silk.NET.Vulkan;

namespace Rendition.Gpu.Vulkan;

/// <summary>
/// A swapchain with its images adopted into the layer, one each, as held: the layer leaves their layouts to
/// <see cref="VulkanSurface"/>, which moves them in and out of drawing.
/// </summary>
internal sealed class HeldSwapchain : IDisposable
{
    private readonly VulkanContext _context;
    private readonly VulkanGpu _gpu;
    private AdoptedTarget[] _images = [];

    public HeldSwapchain(VulkanContext context, VulkanGpu gpu, (int Width, int Height, bool Vsync) window)
    {
        _context = context;
        _gpu = gpu;
        Chain = Make(window);
    }

    public Swapchain Chain { get; private set; }

    private const long ExclusiveRetryMilliseconds = 1000;

    // Whether the game asks for the monitor to itself and can have it, and when it may next ask Windows for it. Kept
    // across swapchains, so making one again doesn't ask again at once.
    private bool _wantsExclusive;
    private long _exclusiveAt;

    /// <summary>
    /// Makes the swapchain again at a new size or vsync, with the monitor to itself or not. After Windows took the
    /// monitor back, it's made without for a second, as a driver may refuse to present a swapchain controlling the
    /// monitor without it. The caller waits for the GPU to be idle first.
    /// </summary>
    public void Remake((int Width, int Height, bool Vsync) window, bool exclusive)
    {
        _wantsExclusive = exclusive && _context.Exclusive is not null;
        bool asksExclusive = _wantsExclusive && Environment.TickCount64 >= _exclusiveAt;
        if (Chain.WantsExclusive || asksExclusive)
        {
            // A swapchain controlling the monitor gives it up before the next one asks for it.
            Dispose();
            Chain = Make(window, asksExclusive);
            return;
        }

        // The new swapchain takes over from the old one, which a driver does much faster than making one from nothing.
        var old = Chain;
        var oldImages = _images;
        Chain = Make(window, replaces: old.Handle);
        foreach (var image in oldImages)
        {
            image.Dispose();
        }

        old.Dispose();
    }

    /// <summary>
    /// Whether the swapchain should be made again to ask for the monitor: the game wants it, and the second since
    /// Windows took it back has passed.
    /// </summary>
    public bool ShouldRetryExclusive => _wantsExclusive && !Chain.WantsExclusive && Environment.TickCount64 >= _exclusiveAt;

    /// <summary>Asks Windows for the monitor, at most once a second, when the swapchain wants it and hasn't it.</summary>
    public void TakeMonitor()
    {
        if (Chain.WantsExclusive && !Chain.HasExclusive && Environment.TickCount64 >= _exclusiveAt)
        {
            _exclusiveAt = Environment.TickCount64 + ExclusiveRetryMilliseconds;
            Chain.TakeMonitor();
        }
    }

    /// <summary>Notes that Windows took the monitor back or refused it, so the next swapchain goes without for a second.</summary>
    public void LostMonitor() => _exclusiveAt = Environment.TickCount64 + ExclusiveRetryMilliseconds;

    /// <summary>The image at <paramref name="index"/>, as a view the layer draws into.</summary>
    public ViewId View(uint index) => _images[index].ForHeld(Chain.Views[index], Chain.Images[index], Chain.Extent.ToGpu());

    public void Dispose()
    {
        foreach (var image in _images)
        {
            image.Dispose();
        }

        Chain.Dispose();
    }

    private Swapchain Make((int Width, int Height, bool Vsync) window, bool exclusive = false, SwapchainKHR replaces = default)
    {
        var swapchain = new Swapchain(_context, (uint)window.Width, (uint)window.Height, !window.Vsync, exclusive, replaces);
        _images = new AdoptedTarget[swapchain.Images.Length];
        for (int i = 0; i < _images.Length; i++)
        {
            _images[i] = new AdoptedTarget(_gpu);
        }

        return swapchain;
    }
}
