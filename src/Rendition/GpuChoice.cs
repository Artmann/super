namespace Rendition;

/// <summary>
/// Decides which backend the renderer starts on. Pure, so the rules can be tested on any machine; the renderer calls it
/// before it loads any GPU library.
/// </summary>
internal static class GpuChoice
{
    /// <summary>Throws when <paramref name="backend"/> can't start on this operating system.</summary>
    /// <exception cref="PlatformNotSupportedException">For <see cref="GpuBackend.Direct3D12"/> off Windows.</exception>
    public static void Check(GpuBackend backend, bool isWindows)
    {
        if (backend == GpuBackend.Direct3D12 && !isWindows)
        {
            throw new PlatformNotSupportedException("Direct3D 12 needs Windows; pick --gpu vulkan or auto on this machine.");
        }
    }
}
