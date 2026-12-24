using Rendition;
using Super.Ui;

namespace Super;

/// <summary>
/// Decides, for each pass of live play's loop, whether a frame is drawn. With <see cref="GraphicsScreen.DrawOnDemand"/>
/// off that is always so. With it on, this finds the reasons for one: the game asked, the player did something, the
/// window or the content changed, the engine has something to show or the interface looks different. When none is found
/// and <see cref="FrameDemand"/> has no frames left, the game rests. When in doubt whether something shows, it draws: a
/// frame too many costs a little, and a picture that is out of date is wrong. See "Drawing on demand" in
/// docs/design/engine.md.
/// </summary>
internal sealed class FramesOnDemand(GameLoop host, GameDisplay display)
{
    private readonly FrameDemand _demand = new();
    private readonly UiChanges _interface = host.DrawSteps.Interface.Changes;
    private bool _noted;
    private Standing _last;

    /// <summary>What a new picture is due for when it changes at all.</summary>
    private readonly record struct Standing((int Width, int Height) Pixels, bool Focused, WindowMode Mode, int ContentReloads, int CodeChanges);

    /// <summary>Notes a reason only the window knows of, such as its picture being damaged. It's kept until the next look.</summary>
    public void Note() => _noted = true;

    /// <summary>
    /// Notes whether the player did anything or holds anything down. Call it when the window's events have come in and
    /// before the ticks that use them up.
    /// </summary>
    public void NoteInput()
    {
        var input = host.Input;
        _noted |= input.Keys.InUse || input.Mouse.Feed.InUse || input.Touches.Feed.InUse || input.Gamepad.Use.InUse;
    }

    /// <summary>
    /// Whether to draw a frame now, after the pass's ticks. When not, the frame's other work is done here: the sounds are
    /// handed over and the interface is brought up to date, which also tells whether it changed.
    /// </summary>
    /// <param name="pixels">The size of the window's picture.</param>
    /// <param name="focused">Whether the window has the keyboard.</param>
    /// <param name="catchingUp">Whether the renderer has more to show of a scene that stands still.</param>
    /// <param name="blend">How far the frame is between the last tick and the next.</param>
    public bool WantsFrame((int Width, int Height) pixels, bool focused, bool catchingUp, float blend)
    {
        _interface.Watching = host.Graphics.Screen.DrawOnDemand;
        if (!_interface.Watching)
        {
            // So turning it on starts with a settled picture.
            _demand.Wake(host.Time.Tick);
            return true;
        }

        if (TakeReasons(new Standing(pixels, focused, display.Mode, host.Content.Data.Reloads, HotReload.Changes)) || catchingUp)
        {
            _demand.Wake(host.Time.Tick);
        }

        if (!_demand.IsDue && (host.DrawSteps.Rest(host.View, host.Ui, (host.ScreenWidth, host.ScreenHeight), blend) | _interface.Take()))
        {
            _demand.WakeForInterface();
        }

        return _demand.IsDue;
    }

    /// <summary>
    /// Counts the frame the game just drew, before it's rendered. While its interface looks different from the last
    /// one's, more follow. <paramref name="settleSeconds"/> is <see cref="RendererCatchUp.SettleSeconds"/>.
    /// </summary>
    public void Drew(float settleSeconds)
    {
        if (_interface.Take())
        {
            _demand.WakeForInterface();
        }

        _demand.Drew(host.Time.Tick, (int)MathF.Ceiling(settleSeconds * host.Time.TicksPerSecond), ProbesTakingTurns());
    }

    // The reflection probes of the frame just drawn that are photographed over and over, one of them a frame.
    private int ProbesTakingTurns()
    {
        int probes = 0;
        foreach (ref readonly var probe in host.View.Indirect.ReflectionProbes)
        {
            if (probe.Update == ProbeUpdate.Always)
            {
                probes++;
            }
        }

        return host.Graphics.Lighting.Reflections ? probes : 0;
    }

    private bool TakeReasons(in Standing now)
    {
        // Each of these is asked every time, as asking is also what sets it back.
        bool found = _noted | now != _last | display.TakeRedraw() | host.DrawSteps.Motion.TakeMoved(host.View);
        _noted = false;
        _last = now;

        var store = host.Content.Store;
        return found || host.Script is not null || host.Stats.Shown || host.Capture.WantsFrame
            || store.Loading.IsLoading || store.Slots.PendingUnloads.Length > 0;
    }
}
