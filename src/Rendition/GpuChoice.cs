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

    /// <summary>
    /// The backends to try, in order, when <paramref name="asked"/> is asked for: <see cref="GpuBackend.Auto"/> is
    /// Vulkan, then Direct3D 12 on Windows, or the other way round when <see cref="Remembered"/> finds Vulkan failed on
    /// this GPU and driver; a backend asked for by name is that one alone, with no fallback.
    /// </summary>
    public static GpuBackend[] Order(GpuBackend asked, bool isWindows, BackendRecord? record, GpuDriver? driver) => asked switch
    {
        GpuBackend.Auto when Remembered(asked, isWindows, record, driver) is not null => [GpuBackend.Direct3D12, GpuBackend.Vulkan],
        GpuBackend.Auto when isWindows => [GpuBackend.Vulkan, GpuBackend.Direct3D12],
        GpuBackend.Auto => [GpuBackend.Vulkan],
        _ => [asked],
    };

    /// <summary>
    /// <paramref name="record"/> when it sends <see cref="GpuBackend.Auto"/> to Direct3D 12 first: on Windows, for the
    /// same GPU name and driver version as <paramref name="driver"/>, in either state. Otherwise null, as for a newer
    /// driver, which tries Vulkan again.
    /// </summary>
    public static BackendRecord? Remembered(GpuBackend asked, bool isWindows, BackendRecord? record, GpuDriver? driver) =>
        asked == GpuBackend.Auto && isWindows && driver is { } current && record is not null && record.IsFor(current) ? record : null;
}
