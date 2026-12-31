using Rendition;

namespace Super;

/// <summary>
/// Plays a <see cref="Transition"/> on the screen during play, such as a fade to black
/// while the game moves the player through a door. Ask for it in your game's constructor.
/// It runs on real ticks, so slow motion doesn't stretch it, and it touches only the world:
/// the interface stays as it is on top. It also steps and applies the <see cref="SplitScreen"/>, which changes what the
/// screen shows in the same places.
/// </summary>
public sealed class Transitions(GameTime time, SplitScreen? split = null)
{
    private Transition? _playing;

    // A fade's change, until it runs at the cut: while this is set the cut is still to come.
    private Action? _atCut;

    private long _ticks;
    private float _skip;
    private Camera _from;
    private Camera _lastShown;
    private bool _shownAny;
    private int _hold;

    // The camera cut since the last frame, which the next frame tells the renderer unless a blend plays.
    private bool _cut;

    /// <summary>
    /// Keeps a fade at its colour once its change has run, until this is cleared, so a scene can load behind it.
    /// Ending the fade clears it.
    /// </summary>
    internal bool HoldAtCut { get; set; }

    // A fade is past its change and kept at its colour.
    private bool Held => HoldAtCut && _atCut is null && _playing?.Kind == TransitionKind.Fade;

    /// <summary>Whether a transition is on screen.</summary>
    public bool IsPlaying => _playing is not null;

    /// <summary>Whether the next frame has something of this to show: a transition, or a cut no frame has shown yet.</summary>
    internal bool WantsFrame => IsPlaying || _cut;

    /// <summary>The transition on screen, or none.</summary>
    public Transition? Playing => _playing;

    /// <summary>
    /// Starts a transition on the next frame, ending any that's playing. Put the change it
    /// covers in <paramref name="atCut"/>, such as moving the player or the camera. A fade
    /// runs it halfway, at the start of that tick, while the screen is all colour; the
    /// rest run it now, since they show the frame from before it.
    /// </summary>
    public void Play(Transition transition, Action? atCut = null) => Start(transition, atCut, skipSeconds: 0f);

    /// <summary>Ends the transition now, running a fade's change if it hasn't happened yet.</summary>
    public void Stop()
    {
        var pending = _atCut;
        HoldAtCut = false;
        _playing = null;
        _atCut = null;
        if (pending is not null)
        {
            pending();
            MarkCut();
        }
    }

    /// <summary>Starts part way in. A cutscene fades in from its colour this way, by skipping the half going out.</summary>
    internal void Start(Transition transition, Action? atCut, float skipSeconds)
    {
        ArgumentNullException.ThrowIfNull(transition);
        Stop();

        if (transition.Kind == TransitionKind.Cut)
        {
            atCut?.Invoke();
            MarkCut();
            return;
        }

        _playing = transition;
        _ticks = 0;
        _skip = skipSeconds;
        _from = _lastShown;
        if (!_shownAny && transition.Kind == TransitionKind.Blend)
        {
            // Nothing has been shown to blend from, so it ends at once.
            _playing = null;
        }

        if (transition.Holds)
        {
            _hold++;
        }

        if (transition.Kind == TransitionKind.Fade)
        {
            _atCut = atCut;
            return;
        }

        atCut?.Invoke();
        MarkCut();
    }

    /// <summary>
    /// Tells the next frame the camera cut to a new shot, so nothing from the last smears into it: motion blur sees no
    /// motion and anti-aliasing starts again. A cutscene marks its cuts, and so does any transition when its change runs.
    /// </summary>
    internal void MarkCut() => _cut = true;

    /// <summary>Moves on a tick, before the game's Update, and makes a fade's change halfway.</summary>
    internal void BeforeUpdate()
    {
        split?.BeforeUpdate();
        if (_playing is null || Held)
        {
            return;
        }

        _ticks++;

        // A frame shows the time between the last tick and this one, so once the tick
        // before this reached the end, every frame from here on shows it finished.
        if ((_ticks - 1) * time.TickSeconds + _skip >= _playing.Seconds)
        {
            Stop();
            return;
        }

        if (_atCut is { } change && _ticks * time.TickSeconds + _skip >= _playing.Seconds / 2f)
        {
            _atCut = null;
            change();
            MarkCut();
        }
    }

    /// <summary>Puts the transition on a frame, after the game and any cutscene have placed the camera.</summary>
    internal void Apply(View view)
    {
        split?.Apply(view);
        var screen = new ScreenTransition { Hold = _hold };
        if (_playing is { } transition)
        {
            float seconds = Held
                ? transition.Seconds / 2f
                : MathF.Max(0f, (_ticks - 1 + view.Blend) * time.TickSeconds) + _skip;
            float amount = transition.AmountAt(seconds);
            if (transition.Kind == TransitionKind.Blend)
            {
                view.Camera(Camera.Lerp(_from, view.Shot, amount));
            }
            else
            {
                screen.Style = transition.Style;
                screen.Amount = amount;
                screen.Color = transition.LinearColor;
                screen.Direction = transition.DirectionVector;
                screen.Center = transition.Center;
                screen.Softness = transition.Softness;
            }
        }

        // A blend moves the camera smoothly from the last shot, so it carries on from the frame before.
        screen.Cut = _cut && _playing?.Kind != TransitionKind.Blend;
        _cut = false;
        view.Effects.Transition = screen;
        _lastShown = view.Shot;
        _shownAny = true;
    }
}
