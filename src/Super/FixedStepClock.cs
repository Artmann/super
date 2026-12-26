namespace Super;

/// <summary>
/// Turns real time into a whole number of ticks, keeping the remainder for next time.
/// This is what lets the display run faster or slower than the simulation.
/// </summary>
internal sealed class FixedStepClock(int ticksPerSecond)
{
    /// <summary>
    /// After a stall, such as dragging the window, the game loses this much time at most.
    /// Without a limit, a slow game would fall further behind trying to catch up.
    /// </summary>
    private const double MaxCatchUpSeconds = 0.25;

    private readonly double _tickSeconds = 1.0 / ticksPerSecond;
    private double _waiting;
    private bool _resumed;

    /// <summary>How far the display is between the last two ticks, from 0 to 1.</summary>
    public float Blend => Math.Clamp((float)(_waiting / _tickSeconds), 0f, 1f);

    /// <summary>
    /// Starts again after time the game didn't play, such as a browser tab in the background: the next
    /// <see cref="Advance"/> counts at most one tick, and the time already waiting is dropped.
    /// </summary>
    public void Resume()
    {
        _waiting = 0;
        _resumed = true;
    }

    /// <summary>
    /// Stands still at the last tick, as a paused game does, so what's drawn is just where that tick left things. The
    /// next <see cref="Advance"/> goes on smoothly from there.
    /// </summary>
    public void Hold() => _waiting = _tickSeconds;

    /// <summary>Adds the time since the last call and returns how many ticks are due.</summary>
    public int Advance(double elapsedSeconds)
    {
        double limit = _resumed ? _tickSeconds : MaxCatchUpSeconds;
        _resumed = false;
        _waiting += Math.Min(elapsedSeconds, limit);
        int ticks = (int)(_waiting / _tickSeconds);
        _waiting -= ticks * _tickSeconds;
        return ticks;
    }
}
