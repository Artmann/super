namespace Super;

/// <summary>
/// The tasks <c>content.Ready()</c> and <c>content.Fetch(...)</c> hand out. Each is finished at the start of a
/// tick on the game's thread, so the code after an <c>await</c> runs there, between ticks, as the game's own code does.
/// </summary>
internal sealed class ContentWaits
{
    private readonly List<Waiter> _waiters = [];

    /// <summary>A task done once <paramref name="isDone"/> says so, or failed once <paramref name="failure"/> gives a reason.</summary>
    public Task Add(Func<bool> isDone, Func<Exception?> failure, CancellationToken cancellation)
    {
        var done = new TaskCompletionSource();
        _waiters.Add(new Waiter(done, isDone, failure, cancellation));
        return done.Task;
    }

    /// <summary>Finishes every task whose wait is over. What runs after them may wait again, for the next tick.</summary>
    public void Settle()
    {
        if (_waiters.Count == 0)
        {
            return;
        }

        var over = new List<(Waiter Waiter, Exception? Failure)>();
        for (int i = _waiters.Count - 1; i >= 0; i--)
        {
            var waiter = _waiters[i];
            var failure = waiter.Cancellation.IsCancellationRequested ? new OperationCanceledException(waiter.Cancellation) : waiter.Failure();
            if (failure is not null || waiter.IsDone())
            {
                _waiters.RemoveAt(i);
                over.Add((waiter, failure));
            }
        }

        // Finished after the list is settled, as each runs its own code at once.
        for (int i = over.Count - 1; i >= 0; i--)
        {
            var (waiter, failure) = over[i];
            if (failure is OperationCanceledException)
            {
                waiter.Done.TrySetCanceled(waiter.Cancellation);
            }
            else if (failure is not null)
            {
                waiter.Done.TrySetException(failure);
            }
            else
            {
                waiter.Done.TrySetResult();
            }
        }
    }

    private sealed record Waiter(TaskCompletionSource Done, Func<bool> IsDone, Func<Exception?> Failure, CancellationToken Cancellation);
}
