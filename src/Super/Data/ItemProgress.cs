namespace Super;

/// <summary>
/// Which named items the window has finished loading. Without a window, or anywhere but the interactive one,
/// everything counts as loaded at once, so the speed of a disk can't change what a seed does. A slot taken again
/// after an unload counts as a new item, so the counts only grow while the list stays as long as the slots.
/// </summary>
internal sealed class ItemProgress
{
    private readonly List<bool> _itemLoaded = [];
    private readonly Dictionary<int, string> _failed = [];
    private int _named;
    private int _loaded;
    private int _batchStart;

    /// <summary>True only in the interactive window, where loading happens over real time.</summary>
    public bool Streaming { get; set; }

    /// <summary>
    /// How long a frame may spend sending finished items to the GPU while streaming, from
    /// <see cref="GraphicsScreen.UploadBudget"/>. One item always goes, however long it takes.
    /// </summary>
    public TimeSpan UploadBudget { get; set; } = TimeSpan.FromMilliseconds(GraphicsScreen.DefaultUploadBudget);

    /// <summary>Set by tests, to keep a loading screen up for as long as they need it.</summary>
    public bool Held { get; set; }

    /// <summary>Whether everything named so far is ready to draw.</summary>
    public bool IsLoaded => !Held && (!Streaming || _loaded >= _named);

    /// <summary>
    /// Whether the window still has items to finish, which it does a few a frame. One that failed isn't being worked on,
    /// so it leaves this false while <see cref="IsLoaded"/> is.
    /// </summary>
    public bool IsLoading => Streaming && _loaded + _failed.Count < _named;

    /// <summary>
    /// How far loading has got, from 0 to 1. It counts what's been named since the last
    /// time everything was loaded, so a second loading screen starts again from 0.
    /// </summary>
    public float Fraction
    {
        get
        {
            if (IsLoaded)
            {
                return 1f;
            }

            return Held ? 0f : (_loaded - _batchStart) / (float)(_named - _batchStart);
        }
    }

    /// <summary>Counts one more item named, not loaded yet, in a new slot or in one an unloaded item left.</summary>
    public void Added(int index)
    {
        if (index > _itemLoaded.Count)
        {
            _itemLoaded.Add(false);
        }
        else
        {
            _itemLoaded[index - 1] = false;
        }

        _named++;
    }

    /// <summary>
    /// Counts the item at <paramref name="index"/> as ready. The window calls this as it finishes each one. An item
    /// already counted isn't counted again, as one dropped before the window saw it is reached by the window later.
    /// </summary>
    public void ItemLoaded(int index)
    {
        _failed.Remove(index);
        if (_itemLoaded[index - 1])
        {
            return;
        }

        _itemLoaded[index - 1] = true;
        _loaded++;
        if (_loaded == _named)
        {
            _batchStart = _loaded;
        }
    }

    /// <summary>
    /// What failed to load, one line per item, such as content a browser couldn't fetch. A failed item isn't loaded, so
    /// <see cref="IsLoaded"/> stays false until it loads on a <see cref="Retry"/> or is unloaded.
    /// </summary>
    public IReadOnlyList<string> Problems => [.. _failed.OrderBy(pair => pair.Key).Select(pair => pair.Value)];

    /// <summary>How many times the game asked to try failed items again. The window starts them again when it changes.</summary>
    public int Retries { get; private set; }

    /// <summary>Records why the item at <paramref name="index"/> failed to load.</summary>
    public void Failed(int index, string problem) => _failed[index] = problem;

    /// <summary>Asks the window to try every failed item again.</summary>
    public void Retry()
    {
        _failed.Clear();
        Retries++;
    }

    /// <summary>Whether the item at <paramref name="index"/> is ready to draw, unloaded or not.</summary>
    public bool IsReady(int index) => !Held && (!Streaming || _itemLoaded[index - 1]);
}
