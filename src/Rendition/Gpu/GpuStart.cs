namespace Rendition.Gpu;

/// <summary>
/// A device made outside the renderer, with what the renderer would otherwise ask Vulkan for: how to make the surface
/// it draws into, given the frames in flight and the window's size and vsync, and the largest image side the device can
/// make. The renderer owns the device from then on and disposes it.
/// </summary>
internal sealed record GpuStart(
    GpuDevice Device, Func<int, (int Width, int Height, bool Vsync), GpuSurface> CreateSurface, int MaxImageSize)
{
    /// <summary>
    /// The surface <see cref="CreateSurface"/> hands out, made already, for whoever started the device to dispose, before
    /// the device, when the renderer fails before taking it. Null when the surface is made only when asked for.
    /// </summary>
    public IDisposable? Unclaimed { get; init; }
}
