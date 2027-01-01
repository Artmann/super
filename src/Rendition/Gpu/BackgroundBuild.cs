using System.Runtime.ExceptionServices;

namespace Rendition.Gpu;

/// <summary>
/// Something slow to make, such as a pipeline, that is made on whichever thread comes to it first: one of
/// <see cref="BackgroundBuilds"/>' through <see cref="Run"/>, or the one that needs it, through <see cref="Result"/>.
/// </summary>
/// <param name="what">What is made, to say what failed, such as "the pipeline of overlay.vert and overlay.frag".</param>
/// <param name="make">Makes it. Runs once at most, on any thread.</param>
internal sealed class BackgroundBuild<T>(string what, Func<T> make)
    where T : struct
{
    // Held while it is made, so a thread that needs the result waits for a build that is running.
    private readonly Lock _gate = new();
    private Func<T>? _make = make;
    private T _result;
    private Exception? _error;
    private volatile bool _done;

    /// <summary>A build that is over, with its result.</summary>
    public static BackgroundBuild<T> Done(T result) => new("", () => result) { _result = result, _make = null, _done = true };

    /// <summary>
    /// What was made. Makes it here when no thread has started to, and waits for one that has. Throws every time when
    /// making it failed.
    /// </summary>
    public T Result
    {
        get
        {
            if (!_done)
            {
                Run();
            }

            if (_error is GpuLostException lost)
            {
                // Keeps the trace of the call that noticed, which a crash report shows.
                ExceptionDispatchInfo.Throw(lost);
            }

            return _error is null
                ? _result
                : throw new InvalidOperationException($"Couldn't build {what}: {_error.Message}", _error);
        }
    }

    /// <summary>Makes it, unless it is made or dropped already. An error is kept for <see cref="Result"/> to throw.</summary>
    public void Run()
    {
        lock (_gate)
        {
            if (_done)
            {
                return;
            }

            try
            {
                _result = _make!();
            }
            catch (Exception e)
            {
                _error = e;
            }

            _make = null;
            _done = true;
        }
    }

    /// <summary>
    /// Gives up the result, for the caller to free. A build that hasn't started never will, and one that is running is
    /// waited for. Returns the default when there is nothing to free.
    /// </summary>
    public T Drop()
    {
        lock (_gate)
        {
            var result = _result;
            (_result, _make, _done) = (default, null, true);
            return result;
        }
    }
}
