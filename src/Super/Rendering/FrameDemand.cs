namespace Super;

/// <summary>
/// Counts the frames still due in a window that draws only for a reason, <see cref="GraphicsScreen.DrawOnDemand"/>. One
/// frame isn't enough for a reason: the picture is blended between the last two ticks, so what a tick changed is whole
/// only after the next ones, and anti-aliasing then builds up over many frames. So each reason is good for a tail of
/// frames. <see cref="FramesOnDemand"/> finds the reasons.
/// </summary>
internal sealed class FrameDemand
{
    /// <summary>
    /// How many frames of a picture that stands still are drawn before it's left alone: as many as a screenshot waits
    /// for anti-aliasing.
    /// </summary>
    public const int SettleFrames = WindowFrames.ScreenshotSettleFrames;

    /// <summary>
    /// How many are drawn when only the interface changed, which is whole at once. The second is there for a frame that
    /// finds the window's surface out of date and isn't shown.
    /// </summary>
    public const int InterfaceFrames = 2;

    /// <summary>How many ticks after a reason the blend between ticks has surely reached what it changed.</summary>
    public const int BlendTicks = 2;

    // How many frames are due once the picture stands still, and how many of them were drawn. The first frames are always
    // drawn, so a window never opens black or half settled.
    private int _due = SettleFrames;
    private int _drawn;
    private int _interfaceFrames;

    // The tick of the last reason.
    private long _since;

    /// <summary>Whether a frame is due.</summary>
    public bool IsDue => _drawn < _due || _interfaceFrames > 0;

    /// <summary>Asks for frames from <paramref name="tick"/> until the whole picture has settled again.</summary>
    public void Wake(long tick)
    {
        _drawn = 0;
        _since = tick;
    }

    /// <summary>Asks for the few frames that show what changed in the interface.</summary>
    public void WakeForInterface() => _interfaceFrames = InterfaceFrames;

    /// <summary>
    /// Counts a frame drawn at <paramref name="tick"/>. <paramref name="settleTicks"/> is how long after a reason the
    /// picture moves on by the clock, such as an exposure adapting; frames drawn meanwhile don't use up the tail.
    /// <paramref name="turns"/> is how many frames the parts drawn one a frame take to all come round, the
    /// <see cref="ProbeUpdate.Always"/> reflection probes. The tail is that much longer, so each is drawn once more after
    /// the scene stands still, and the picture then settles with it.
    /// </summary>
    public void Drew(long tick, int settleTicks, int turns)
    {
        _interfaceFrames = Math.Max(_interfaceFrames - 1, 0);
        _due = SettleFrames + turns;
        if (tick >= _since + Math.Max(settleTicks, BlendTicks))
        {
            _drawn = Math.Min(_drawn + 1, _due);
        }
    }
}
