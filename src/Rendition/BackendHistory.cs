using Rendition.Gpu.D3D12;

namespace Rendition;

/// <summary>
/// How Vulkan, and Direct3D 12 after it, went on this GPU and driver before, for <see cref="GpuBackend.Auto"/> on Windows: the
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
    public bool Marked => _marked is not null;

    /// <summary>The backend this run's start mark is for, or null when it wrote none.</summary>
    private GpuBackend? _marked;

    /// <summary>The GPU Direct3D 12 ranks fastest, and its driver's version; null off Windows or when DXGI can't say.</summary>
    internal GpuDriver? Driver { get; }

    /// <summary>The record as it was when the run began, or null when there was none.</summary>
    internal BackendRecord? Record { get; }

    /// <summary>Reads the record in <paramref name="folder"/> and, on Windows, which GPU and driver this machine has.</summary>
    public static BackendHistory Open(string folder) =>
        new(folder, OperatingSystem.IsWindows() ? D3D12Driver.Fastest() : null, BackendRecord.Read(folder));

    /// <summary>
    /// Writes the start mark for <paramref name="backend"/>, before it makes its device, so a crash leaves it behind:
    /// "starting on Vulkan", or for Direct3D 12 after Vulkan failed, the record kept as it is with
    /// <see cref="BackendState.Direct3D12Starting"/>. Does nothing when the GPU isn't known, for Direct3D 12 without a
    /// record of Vulkan failing, or when the game has to stay on Vulkan, so that record stays.
    /// </summary>
    internal void MarkStarting(GpuBackend backend)
    {
        if (Driver is not { } driver || Record?.State == BackendState.VulkanOnly)
        {
            return;
        }

        if (backend == GpuBackend.Direct3D12)
        {
            if (Record is null)
            {
                return;
            }

            (Record with { State = BackendState.Direct3D12Starting }).Write(Folder);
        }
        else
        {
            new BackendRecord(driver.Name, driver.Version, BackendState.Starting, StoppedEarly).Write(Folder);
        }

        _marked = backend;
    }

    /// <summary>
    /// Takes this run's mark away again, when its backend couldn't start and the run falls back by itself: the record
    /// goes back to how the run found it, or away when the mark was Vulkan's.
    /// </summary>
    internal void Unmark()
    {
        if (_marked is null)
        {
            return;
        }

        PutBack();
        _marked = null;
    }

    /// <summary>
    /// Called once play has drawn for long enough, or closed without a crash: the backend this run marked works here.
    /// A Vulkan mark is cleared, so Vulkan stays first; a Direct3D 12 mark puts back the record of Vulkan failing, so
    /// Direct3D 12 stays first. A record changed since, such as a failure, is left alone. The run stays marked, so a
    /// device Vulkan loses later is still recorded by <see cref="Failed"/>.
    /// </summary>
    public void Settled()
    {
        if (_marked is not { } backend)
        {
            return;
        }

        var expected = backend == GpuBackend.Direct3D12 ? BackendState.Direct3D12Starting : BackendState.Starting;
        if (BackendRecord.Read(Folder)?.State == expected)
        {
            PutBack();
        }
    }

    // The record as the run found it, in place of this run's mark: Vulkan's record of failing under a Direct3D 12 mark,
    // and no record under a Vulkan one.
    private void PutBack()
    {
        if (_marked == GpuBackend.Direct3D12 && Record is not null)
        {
            Record.Write(Folder);
        }
        else
        {
            BackendRecord.Clear(Folder);
        }
    }

    /// <summary>
    /// Records that this game makes shaders Direct3D 12 can't run, because of <paramref name="reason"/>, so every later
    /// start under <see cref="GpuBackend.Auto"/> uses Vulkan first and never marks or records it again. This run's mark
    /// goes, so nothing later puts the record of Vulkan failing back.
    /// </summary>
    internal void KeepOnVulkan(string reason)
    {
        new BackendRecord(Driver?.Name ?? "", Driver?.Version ?? "", BackendState.VulkanOnly, reason).Write(Folder);
        _marked = null;
    }

    /// <summary>
    /// Records that Vulkan failed on this GPU and driver, because of <paramref name="reason"/>, so the next start under
    /// <see cref="GpuBackend.Auto"/> uses Direct3D 12. Only a run that wrote a Vulkan mark records; returns whether it did.
    /// </summary>
    public bool Failed(string reason)
    {
        if (_marked != GpuBackend.Vulkan || Driver is not { } driver)
        {
            return false;
        }

        new BackendRecord(driver.Name, driver.Version, BackendState.Failed, reason).Write(Folder);
        return true;
    }
}
