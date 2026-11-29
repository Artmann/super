namespace Rendition.Gpu;

/// <summary>
/// A device made outside the renderer, with what the renderer would otherwise ask Vulkan for: how to make the surface
/// it draws into, given the frames in flight and the window's size and vsync, and the largest image side the device can
/// make. The renderer owns the device from then on and disposes it.
/// </summary>
internal sealed record GpuStart(
    GpuDevice Device, Func<int, (int Width, int Height, bool Vsync), GpuSurface> CreateSurface, int MaxImageSize);
