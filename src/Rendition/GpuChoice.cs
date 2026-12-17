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
    /// same GPU name and driver version as <paramref name="driver"/>, when Vulkan was starting or failed. Otherwise null,
    /// as for a newer driver, which tries Vulkan again, when Direct3D 12 crashed too (<see cref="Retried"/>), or when
    /// the game makes shaders Direct3D 12 can't run (<see cref="BackendState.VulkanOnly"/>).
    /// </summary>
    public static BackendRecord? Remembered(GpuBackend asked, bool isWindows, BackendRecord? record, GpuDriver? driver) =>
        ForThisGpu(asked, isWindows, record, driver) is { State: BackendState.Starting or BackendState.Failed } found
            ? found
            : null;

    /// <summary>
    /// <paramref name="record"/> when Direct3D 12, used because Vulkan failed on this GPU and driver, then crashed too,
    /// so <see cref="GpuBackend.Auto"/> goes back to Vulkan first rather than stay on a backend that doesn't work either.
    /// Otherwise null.
    /// </summary>
    public static BackendRecord? Retried(GpuBackend asked, bool isWindows, BackendRecord? record, GpuDriver? driver) =>
        ForThisGpu(asked, isWindows, record, driver) is { State: BackendState.Direct3D12Starting } found ? found : null;

    // The record when auto reads it: on Windows, for the GPU name and driver version this machine has.
    private static BackendRecord? ForThisGpu(GpuBackend asked, bool isWindows, BackendRecord? record, GpuDriver? driver) =>
        asked == GpuBackend.Auto && isWindows && driver is { } current && record is not null && record.IsFor(current) ? record : null;
}
