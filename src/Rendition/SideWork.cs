namespace Rendition;

/// <summary>
/// One piece of a frame's work that another core may do while the render thread does something else. When no core has
/// started it by the time its result is needed, the render thread does it itself, so it's never waited for longer than
/// it takes, and it runs the same on one thread, as in a browser. It must touch nothing the render thread uses
/// meanwhile. Allocates nothing once made, so a frame can start it every time.
/// </summary>
internal sealed class SideWork(Action work) : IThreadPoolWorkItem
{
    private const int Done = 0;
    private const int Waiting = 1;
    private const int Running = 2;

    private static readonly bool OneThread = OperatingSystem.IsBrowser() || Environment.ProcessorCount == 1;

    private int _state = Done;

    // Whether the thread pool still holds this, which it can for a while after the render thread did the work itself.
    private int _queued;
    private Exception? _failure;

    /// <summary>
    /// Offers the work to another core when it's <paramref name="worthSharing"/>, which work of a few microseconds isn't.
    /// Disposing what this returns makes sure the work is done, and throws what it threw.
    /// </summary>
    public Started Start(bool worthSharing = true)
    {
        Volatile.Write(ref _state, Waiting);
        if (worthSharing && !OneThread && Interlocked.Exchange(ref _queued, 1) == 0)
        {
            ThreadPool.UnsafeQueueUserWorkItem(this, preferLocal: false);
        }

        return new Started(this);
    }

    void IThreadPoolWorkItem.Execute()
    {
        // Before taking the work, so a start that comes after this is queued again.
        Interlocked.Exchange(ref _queued, 0);
        RunIfWaiting();
    }

    private void RunIfWaiting()
    {
        if (Interlocked.CompareExchange(ref _state, Running, Waiting) != Waiting)
        {
            return;
        }

        try
        {
            work();
        }
        catch (Exception exception)
        {
            _failure = exception;
        }

        Volatile.Write(ref _state, Done);
    }

    private void Finish()
    {
        RunIfWaiting();
        var spin = new SpinWait();
        while (Volatile.Read(ref _state) != Done)
        {
            // Never sleeps a whole millisecond, which is longer than the work.
            spin.SpinOnce(sleep1Threshold: -1);
        }

        if (_failure is { } failure)
        {
            _failure = null;
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
        }
    }

    /// <summary>Work that was started. Dispose it before using what the work made.</summary>
    public readonly ref struct Started(SideWork work)
    {
        public void Dispose() => work.Finish();
    }
}
