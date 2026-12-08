namespace Super.Ui;

/// <summary>
/// The components in a tree that read something with <see cref="UiView.Use"/>. Each update asks them all whether what
/// they read has changed, before the tree is brought up to date, and the ones that say yes run their Body again.
/// </summary>
internal sealed class UiSelectors
{
    private readonly List<UiBodyHooks> _components = [];

    public void Add(UiBodyHooks component) => _components.Add(component);

    /// <summary>Stops asking a component that left the tree.</summary>
    public void Forget(UiBodyHooks component) => _components.Remove(component);

    public void Poll()
    {
        // By index: a component that changed marks its node, which doesn't touch this list.
        for (int i = 0; i < _components.Count; i++)
        {
            _components[i].Poll();
        }
    }
}

/// <summary>One <see cref="UiView.Use"/> in a component's Body, whatever it selects.</summary>
internal abstract class UiSelection
{
    /// <summary>Runs the selector, and returns whether its value differs from the one Body last got.</summary>
    public abstract bool Poll();
}

/// <summary>A selector as the last run of Body gave it, and the value that run got from it.</summary>
internal sealed class UiSelection<T>(Func<T> select) : UiSelection
{
    private Func<T> _select = select;
    private T _value = default!;

    /// <summary>Takes this run's selector, so it reads what the component holds now, and returns its value.</summary>
    public T Read(Func<T> select)
    {
        _select = select;
        _value = select();
        return _value;
    }

    // The new value isn't kept here: the run of Body that follows reads it again.
    public override bool Poll() => !EqualityComparer<T>.Default.Equals(_select(), _value);
}
