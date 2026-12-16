using Rendition;

namespace Super;

/// <summary>
/// Clears the "starting on Vulkan" mark in <paramref name="folder"/> once play has presented frames for
/// <see cref="Settled"/>, or when the player closes the game sooner. A mark still there at the next start means this run
/// crashed, and <c>auto</c> then draws with Direct3D 12. A <see cref="BackendState.Failed"/> record is left alone.
/// </summary>
internal sealed class BackendWatch(TimeProvider time, string folder)
{
    /// <summary>How long play presents frames before Vulkan counts as working on this GPU.</summary>
    internal static readonly TimeSpan Settled = TimeSpan.FromSeconds(5);

    private long? _first;
    private bool _done;

    /// <summary>Called after each frame play presents.</summary>
    public void Presented()
    {
        if (_done)
        {
            return;
        }

        _first ??= time.GetTimestamp();
        if (time.GetElapsedTime(_first.Value) >= Settled)
        {
            Closed();
        }
    }

    /// <summary>Called when play ends without a crash, so quitting early doesn't count as one.</summary>
    public void Closed()
    {
        if (_done)
        {
            return;
        }

        _done = true;
        if (BackendRecord.Read(folder)?.State == BackendState.Starting)
        {
            BackendRecord.Clear(folder);
        }
    }
}
