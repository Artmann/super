namespace Super;

/// <summary>
/// Turns what <see cref="Content"/> names into something drawable. The slow part of each
/// item runs on a background thread, and the upload runs on the main thread inside
/// <see cref="Update"/> or <see cref="Get"/>, since only that thread may touch the GPU.
/// While streaming, finished items upload until the frame's <see cref="ItemProgress.UploadBudget"/> is used, and at
/// least one does, so a loading screen keeps moving and many small items still land in a few frames.
/// Otherwise everything uploads before the frame is drawn, in the order it was named.
/// In a browser, an item whose content hasn't arrived from the game's sources waits for it without holding anything
/// up, and starts again once it has. One whose content can't arrive is failed until the game asks to retry.
/// </summary>
internal sealed class ContentLoader<TLoaded>(
    TLoaded first,
    Func<object, object> prepare,
    Func<object, Content, TLoaded> upload,
    Func<object, string>? describe = null)
    where TLoaded : class
{
    private readonly List<TLoaded?> _loaded = [first];
    private readonly List<Task<object>?> _preparing = [null];

    /// <summary>What each waiting item waits for to arrive. A failed one keeps it until the game retries.</summary>
    private readonly List<Task?> _arriving = [null];

    private int _firstWaiting = 1;
    private int _retries;

    /// <summary>How deep in uploads the loader is, as one item's upload can need another item.</summary>
    private int _uploading;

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
        RetryFailed(content);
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
            else if (IsDue(i))
            {
                Finish(i, content);
                if (Clock.GetElapsedTime(started) >= content.Store.Loading.UploadBudget)
                {
                    return;
                }
            }
        }
    }

    /// <summary>
    /// Hands back an item, waiting for it if it isn't ready. Something being drawn can't wait for later. Null when its
    /// content hasn't arrived, or failed to; inside another item's upload that throws instead, so that item waits too.
    /// </summary>
    public TLoaded? Get(int index, Content content)
    {
        var loaded = _loaded[index] ?? Finish(index, content);
        if (loaded is null && _uploading > 0)
        {
            throw new ObjectNotHereException(Describe(index, content), _arriving[index]!);
        }

        return loaded;
    }

    /// <summary>What the item at <paramref name="index"/> waits for to arrive, or null when it isn't waiting.</summary>
    public Task? ArrivalOf(int index) => _arriving[index];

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
            _arriving[index] = null;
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
            _arriving[index] = null;
            _preparing[index] = Start(() => prepare(item));
            _firstWaiting = Math.Min(_firstWaiting, index);
        }

        store.Slots.ClearRetaken();
        while (_loaded.Count <= items.Count)
        {
            object item = items[_loaded.Count - 1];
            _loaded.Add(null);
            _arriving.Add(null);
            _preparing.Add(Start(() => prepare(item)));
        }

        store.Slots.Seen = _loaded.Count - 1;
    }

    /// <summary>Starts every failed item again once the game has asked to retry.</summary>
    private void RetryFailed(Content content)
    {
        if (_retries == content.Store.Loading.Retries)
        {
            return;
        }

        _retries = content.Store.Loading.Retries;
        for (int i = 1; i < _arriving.Count; i++)
        {
            // Handed an arrival that's done, the item starts its prepare step again, which fetches anew.
            if (_arriving[i] is { IsCompleted: true, IsCompletedSuccessfully: false })
            {
                _arriving[i] = Task.CompletedTask;
                _firstWaiting = Math.Min(_firstWaiting, i);
            }
        }
    }

    /// <summary>
    /// Whether the item's content is here, starting its prepare step again if it just arrived. An item whose content
    /// failed to arrive is recorded as failed.
    /// </summary>
    private bool HasArrived(int index, Content content)
    {
        if (_arriving[index] is not { } arrival)
        {
            return true;
        }

        if (!arrival.IsCompleted)
        {
            return false;
        }

        if (!arrival.IsCompletedSuccessfully)
        {
            content.Store.Loading.Failed(index, $"{Describe(index, content)} failed to load: {Reason(arrival)}");
            return false;
        }

        object item = content.Store.Items[index - 1];
        _arriving[index] = null;
        _preparing[index] = Start(() => prepare(item));
        return true;
    }

    /// <summary>Whether the item at <paramref name="index"/> can go on, or fail, without waiting for a thread or a fetch.</summary>
    private bool IsDue(int index)
    {
        if (_arriving[index] is { } arrival)
        {
            return arrival.IsCompleted;
        }

        var preparing = _preparing[index]!;
        return preparing.IsCompleted || preparing.Status == TaskStatus.Created;
    }

    /// <summary>Uploads the item, or returns null when it waits for its content to arrive, or failed to get it.</summary>
    private TLoaded? Finish(int index, Content content)
    {
        if (!HasArrived(index, content))
        {
            return null;
        }

        var preparing = _preparing[index]!;
        if (preparing.Status == TaskStatus.Created)
        {
            preparing.RunSynchronously();
        }

        TLoaded loaded;
        _uploading++;
        try
        {
            // Rethrows here, on the main thread, if the background work failed.
            object prepared = preparing.GetAwaiter().GetResult();
            loaded = upload(prepared, content);
        }
        catch (ObjectNotHereException notHere)
        {
            _preparing[index] = null;
            _arriving[index] = notHere.Arrival;
            return null;
        }
        finally
        {
            _uploading--;
        }

        _loaded[index] = loaded;
        _preparing[index] = null;
        content.Store.Uploaded(index);
        content.Store.Loading.ItemLoaded(index);
        return loaded;
    }

    private string Describe(int index, Content content)
    {
        object item = content.Store.Items[index - 1];
        return describe?.Invoke(item) ?? item.ToString() ?? $"Item {index}";
    }

    private static string Reason(Task arrival) =>
        arrival.Exception?.InnerException?.Message ?? "it was cancelled.";
}
