namespace Super.Ui;

/// <summary>
/// What a component keeps between runs of its Body: its states, in the order Body asks
/// for them, and the states it read last run. When one of those changes, the component
/// is told, so it runs again on the next update.
/// </summary>
internal sealed class UiBodyHooks(Action changed, UiClock clock)
{
    [ThreadStatic]
    private static UiBodyHooks? _running;

    private readonly List<object> _slots = [];
    private readonly List<Action> _stopReading = [];
    private int _nextSlot;
    private int _reached;
    private Type? _component;
    private bool _selects;

    /// <summary>The hooks of the component whose Body is running, which is who reads of state belong to.</summary>
    public static UiBodyHooks? Running => _running;

    /// <summary>What a <see cref="Guarded"/> view's content threw, once it has. The view shows something else from then on.</summary>
    public Exception? Failure { get; set; }

    /// <summary>What the component sits in, as it was for this run of Body.</summary>
    public UiEnvironment Environment { get; private set; } = UiEnvironment.Default;

    /// <summary>
    /// Runs a component's Body with these hooks. What it read last run is forgotten first,
    /// so only what this run reads counts.
    /// </summary>
    public TView Run<TView>(TView component, UiEnvironment environment, Func<TView, TView> body)
        where TView : notnull
    {
        StopReading();
        Environment = environment;
        _nextSlot = 0;
        _component = component.GetType();
        var outer = _running;
        _running = this;
        try
        {
            return body(component);
        }
        finally
        {
            _running = outer;
            _reached = _nextSlot;
        }
    }

    /// <summary>The next slot Body asks for, made from the initial value on the first run.</summary>
    public TSlot UseSlot<TValue, TSlot>(TValue initial, Func<TValue, TSlot> make)
        where TSlot : class
    {
        if (_nextSlot == _slots.Count)
        {
            _slots.Add(make(initial));
        }

        if (_slots[_nextSlot++] is not TSlot slot)
        {
            throw new InvalidOperationException(
                $"{_component!.Name} called Use, UseState or UseAnimation in a different order than last time. Call them the same way on every run of Body.");
        }

        return slot;
    }

    /// <summary>
    /// The next selector slot's value, read now with this run's selector. From its first one on, the component
    /// is asked each update whether what it selects has changed.
    /// </summary>
    public T Select<T>(Func<T> select)
    {
        var selection = UseSlot(select, static first => new UiSelection<T>(first));
        if (!_selects)
        {
            _selects = true;
            clock.Watch(this);
        }

        try
        {
            return selection.Read(select);
        }
        catch (Exception thrown)
        {
            throw new InvalidOperationException($"A selector in {_component!.Name} threw: {thrown.Message}", thrown);
        }
    }

    /// <summary>
    /// Asks each selector the last run of Body called whether its value changed since, and tells the component at
    /// the first that did. One that Body no longer calls isn't asked: its value is shown nowhere.
    /// </summary>
    public void Poll()
    {
        for (int i = 0; i < _reached; i++)
        {
            if (_slots[i] is UiSelection selection && Differs(selection))
            {
                Changed();
                return;
            }
        }
    }

    // A selector that throws here counts as changed. The poll runs before the tree takes this update's views, so
    // the view may be about to go along with what it read, such as a row whose unit was just removed. If it stays,
    // its Body runs again and the selector throws there, with the component's name.
    private static bool Differs(UiSelection selection)
    {
        try
        {
            return selection.Poll();
        }
        catch (Exception)
        {
            return true;
        }
    }

    /// <summary>
    /// The next animation slot's value at this frame's time, heading for <paramref name="target"/>. A new one
    /// rests at <paramref name="from"/>, or at the target, so one from elsewhere sets off on its first run.
    /// While it's on its way, Body runs again next frame.
    /// </summary>
    public float Animate(float target, float seconds, Easing easing, float? from)
    {
        var animation = UseSlot(from ?? target, static value => new UiAnimation(value));
        double now = clock.Now;
        if (animation.To != target || Environment.Still)
        {
            animation.Retarget(target, now, Environment.Still ? 0f : seconds, easing);
        }

        if (!animation.Arrived(now))
        {
            clock.NextFrame(this);
        }

        return animation.At(now);
    }

    /// <summary>The interface's time in seconds. Body runs again every frame while it reads it, unless motion is off.</summary>
    public double Time()
    {
        if (Environment.Still)
        {
            return 0.0;
        }

        clock.NextFrame(this);
        return clock.Now;
    }

    /// <summary>Remembers how to stop reading a state, for when Body runs again or the component goes.</summary>
    public void Reading(Action stop) => _stopReading.Add(stop);

    /// <summary>Tells the component that a state it read has changed.</summary>
    public void Changed() => changed();

    public void StopReading()
    {
        foreach (var stop in _stopReading)
        {
            stop();
        }

        _stopReading.Clear();
    }
}
