namespace Rendition.Gpu;

/// <summary>
/// The threads slow builds run on, in the order they were added. A renderer makes most of its pipelines as it starts
/// and few after that, so a thread starts when there is work for it and ends after a second without any. They are its own
/// threads, not the pool's, since a driver can take a second over one pipeline and the game's tasks would wait behind it.
/// </summary>
/// <param name="mostThreads">The most threads that build at once.</param>
/// <param name="linger">How long a thread without work waits for more before it ends, a second unless given.</param>
internal sealed class BackgroundBuilds(int mostThreads, TimeSpan? linger = null) : IDisposable
{
    /// <summary>
    /// How many threads build a renderer's pipelines: half the CPU's, 7 at most. The thread that starts the game has the
    /// rest of the renderer to make, and on a CPU with 16 threads, 15 of them building made the first frame later than 7 did.
    /// </summary>
    public static int PipelineThreads => Math.Clamp(Environment.ProcessorCount / 2, 1, 7);

    private readonly TimeSpan _linger = linger ?? TimeSpan.FromSeconds(1);

    // As much as a main thread has on Linux. Drivers compile shaders on the thread that asks, and recurse deeply.
    private const int StackSize = 8 * 1024 * 1024;

    private readonly object _gate = new();
    private readonly Queue<Action> _waiting = new();
    private readonly List<Thread> _threads = [];
    private int _idle;
    private bool _stopped;

    /// <summary>Runs <paramref name="build"/>, which must not throw, on one of the threads. After <see cref="Dispose"/> it does nothing.</summary>
    public void Add(Action build)
    {
        lock (_gate)
        {
            if (_stopped)
            {
                return;
            }

            _waiting.Enqueue(build);
            if (_idle >= _waiting.Count)
            {
                Monitor.Pulse(_gate);
            }
            else if (_threads.Count < mostThreads)
            {
                var thread = new Thread(Work, StackSize) { IsBackground = true, Name = "Pipeline builds" };
                _threads.Add(thread);
                thread.Start();
            }
        }
    }

    /// <summary>Drops the builds that haven't started, and waits for the ones that have.</summary>
    public void Dispose()
    {
        Thread[] threads;
        lock (_gate)
        {
            _stopped = true;
            _waiting.Clear();
            threads = [.. _threads];
            Monitor.PulseAll(_gate);
        }

        foreach (var thread in threads)
        {
            thread.Join();
        }
    }

    private void Work()
    {
        while (Next() is { } build)
        {
            build();
        }
    }

    // The next build, waiting a while for one, or null when this thread is to end.
    private Action? Next()
    {
        lock (_gate)
        {
            while (_waiting.Count == 0 && !_stopped)
            {
                _idle++;
                bool woken = Monitor.Wait(_gate, _linger);
                _idle--;
                if (!woken)
                {
                    break;
                }
            }

            if (_waiting.TryDequeue(out var build))
            {
                return build;
            }

            _threads.Remove(Thread.CurrentThread);
            return null;
        }
    }
}
