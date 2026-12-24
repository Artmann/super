using Rendition;

namespace Super;

/// <summary>
/// Tells <paramref name="history"/> that this run's backend works once play has presented frames for
/// <see cref="Settled"/>, or when the player closes the game sooner. A start mark still there at the next start means this
/// run crashed: after Vulkan, <c>auto</c> then draws with Direct3D 12, and after Direct3D 12, it tries Vulkan again.
/// A <see cref="BackendState.Failed"/> record is left alone.
/// </summary>
internal sealed class BackendWatch(TimeProvider time, BackendHistory history)
{
    /// <summary>How long play presents frames before the backend counts as working on this GPU.</summary>
    internal static readonly TimeSpan Settled = TimeSpan.FromSeconds(5);

    private long? _first;
    private bool _done;

    /// <summary>Called after each frame play presents, and each time it has none to draw, since the last one is still up.</summary>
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
        history.Settled();
    }
}
