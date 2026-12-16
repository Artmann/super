using Rendition.Gpu.D3D12;

namespace Rendition;

/// <summary>
/// How Vulkan went on this GPU and driver before, for <see cref="GpuBackend.Auto"/> on Windows: the
/// <see cref="BackendRecord"/> in the player's folder, read once, and the GPU it's compared with. Made before the window,
/// so the window and the renderer see the same order. Runs nobody plays, such as screenshots, have none.
/// </summary>
public sealed class BackendHistory
{
    /// <summary>The reason a start mark left behind gives: the run before stopped while it was starting.</summary>
    internal const string StoppedEarly = "it stopped before it had drawn for 5 seconds";

    internal BackendHistory(string folder, GpuDriver? driver, BackendRecord? record)
    {
        Folder = folder;
        Driver = driver;
        Record = record;
    }

    /// <summary>The user data folder the record is kept in.</summary>
    public string Folder { get; }

    /// <summary>Whether this run wrote a start mark, which play clears once it has drawn for a while.</summary>
    public bool Marked { get; private set; }

    /// <summary>The GPU Direct3D 12 ranks fastest, and its driver's version; null off Windows or when DXGI can't say.</summary>
    internal GpuDriver? Driver { get; }

    /// <summary>The record as it was when the run began, or null when there was none.</summary>
    internal BackendRecord? Record { get; }

    /// <summary>Reads the record in <paramref name="folder"/> and, on Windows, which GPU and driver this machine has.</summary>
    public static BackendHistory Open(string folder) =>
        new(folder, OperatingSystem.IsWindows() ? D3D12Driver.Fastest() : null, BackendRecord.Read(folder));

    /// <summary>
    /// Writes the "starting on Vulkan" mark, before Vulkan makes its device, so a crash leaves it behind. Does nothing when
    /// the GPU isn't known.
    /// </summary>
    internal void MarkStarting()
    {
        if (Driver is not { } driver)
        {
            return;
        }

        new BackendRecord(driver.Name, driver.Version, BackendState.Starting, StoppedEarly).Write(Folder);
        Marked = true;
    }

    /// <summary>Takes this run's mark away again, when Vulkan couldn't start and the run falls back by itself.</summary>
    internal void Unmark()
    {
        if (Marked)
        {
            BackendRecord.Clear(Folder);
            Marked = false;
        }
    }

    /// <summary>
    /// Records that Vulkan failed on this GPU and driver, because of <paramref name="reason"/>, so the next start under
    /// <see cref="GpuBackend.Auto"/> uses Direct3D 12. Only a run that wrote a mark records; returns whether it did.
    /// </summary>
    public bool Failed(string reason)
    {
        if (!Marked || Driver is not { } driver)
        {
            return false;
        }

        new BackendRecord(driver.Name, driver.Version, BackendState.Failed, reason).Write(Folder);
        return true;
    }
}
