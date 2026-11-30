namespace Super;

/// <summary>
/// Turns what <see cref="Content"/> names into something drawable. The slow part of each
/// item runs on a background thread, and the upload runs on the main thread inside
/// <see cref="Update"/> or <see cref="Get"/>, since only that thread may touch the GPU.
/// While streaming, finished items upload until the frame's <see cref="ItemProgress.UploadBudget"/> is used, and at
/// least one does, so a loading screen keeps moving and many small items still land in a few frames.
/// Otherwise everything uploads before the frame is drawn, in the order it was named.
/// </summary>
internal sealed class ContentLoader<TLoaded>(TLoaded first, Func<object, object> prepare, Func<object, Content, TLoaded> upload)
    where TLoaded : class
{
    private readonly List<TLoaded?> _loaded = [first];
    private readonly List<Task<object>?> _preparing = [null];
    private int _firstWaiting = 1;

    /// <summary>
    /// Starts an item's background work. A thread pool task, unless a test needs work that waits on it to
    /// have threads of its own, so a busy pool can't hold it up. In a browser, which has one thread, it is
    /// <see cref="OnMainThread"/>.
    /// </summary>
    public Func<Func<object>, Task<object>> Start { get; init; } = OperatingSystem.IsBrowser() ? OnMainThread : work => Task.Run(work);

    /// <summary>
    /// Leaves the work unstarted, to run on the main thread when its item uploads, and count against the frame's
    /// upload budget. A browser can't wait for a thread: the pool's work would only run once the frame had ended.
    /// </summary>
    public static Task<object> OnMainThread(Func<object> work) => new(work);

    /// <summary>What the uploads are timed by, so a test can say how long each one takes.</summary>
    public TimeProvider Clock { get; init; } = TimeProvider.System;

    /// <summary>Starts anything newly named, then uploads what this frame should.</summary>
    public void Update(Content content)
    {
        long started = Clock.GetTimestamp();
        StartNamed(content.Store);
        while (_firstWaiting < _loaded.Count && _loaded[_firstWaiting] is not null)
        {
            _firstWaiting++;
        }

        for (int i = _firstWaiting; i < _loaded.Count; i++)
        {
            if (_loaded[i] is not null)
            {
                continue;
            }

            if (!content.Store.Loading.Streaming)
            {
                Finish(i, content);
            }
            else if (_preparing[i]!.IsCompleted || _preparing[i]!.Status == TaskStatus.Created)
            {
                Finish(i, content);
                if (Clock.GetElapsedTime(started) >= content.Store.Loading.UploadBudget)
                {
                    return;
                }
            }
        }
    }

    /// <summary>Hands back an item, waiting for it if it isn't ready. Something being drawn can't wait for later.</summary>
    public TLoaded Get(int index, Content content) => _loaded[index] ?? Finish(index, content);

    /// <summary>
    /// Takes what a slot holds and leaves a marker in its place. An item still being
    /// prepared is dropped unfinished and counted as loaded, so nothing waits for it.
    /// </summary>
    public TLoaded? Take(int index, TLoaded marker, Content content)
    {
        var loaded = _loaded[index];
        _loaded[index] = marker;
        if (loaded is null)
        {
            _preparing[index] = null;
            content.Store.Loading.ItemLoaded(index);
        }

        return loaded;
    }

    /// <summary>Starts preparing what was named since the last frame, in a new slot or one an unloaded item gave back.</summary>
    private void StartNamed(ContentItems store)
    {
        var items = store.Items;
        foreach (int index in store.Slots.Retaken)
        {
            object item = items[index - 1];
            _loaded[index] = null;
            _preparing[index] = Start(() => prepare(item));
            _firstWaiting = Math.Min(_firstWaiting, index);
        }

        store.Slots.ClearRetaken();
        while (_loaded.Count <= items.Count)
        {
            object item = items[_loaded.Count - 1];
            _loaded.Add(null);
            _preparing.Add(Start(() => prepare(item)));
        }

        store.Slots.Seen = _loaded.Count - 1;
    }

    private TLoaded Finish(int index, Content content)
    {
        var preparing = _preparing[index]!;
        if (preparing.Status == TaskStatus.Created)
        {
            preparing.RunSynchronously();
        }

        // Rethrows here, on the main thread, if the background work failed.
        object prepared = preparing.GetAwaiter().GetResult();
        var loaded = upload(prepared, content);
        _loaded[index] = loaded;
        _preparing[index] = null;
        content.Store.Loading.ItemLoaded(index);
        return loaded;
    }
}
