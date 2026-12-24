using Rendition;

namespace Super.Tests;

public class SideWorkTests
{
    [Fact]
    public void Another_thread_does_the_work_while_the_caller_goes_on()
    {
        int worker = 0;
        using var done = new ManualResetEventSlim();
        var work = new SideWork(() =>
        {
            worker = Environment.CurrentManagedThreadId;
            done.Set();
        });

        using (work.Start())
        {
            Assert.True(done.Wait(TimeSpan.FromSeconds(30)), "No other thread took the work.");
        }

        Assert.NotEqual(Environment.CurrentManagedThreadId, worker);
    }

    [Fact]
    public void Work_not_worth_sharing_is_done_by_the_caller_at_the_end()
    {
        int worker = 0;
        var work = new SideWork(() => worker = Environment.CurrentManagedThreadId);

        using (work.Start(worthSharing: false))
        {
            Assert.Equal(0, worker);
        }

        Assert.Equal(Environment.CurrentManagedThreadId, worker);
    }

    [Fact]
    public void Every_start_runs_the_work_once_and_allocates_next_to_nothing()
    {
        // Not counted with Interlocked, so two threads in the work at once would lose some.
        const int Starts = 10_000;
        int runs = 0;
        var work = new SideWork(() => runs++);
        long before = 0;
        for (int start = 0; start < 2 * Starts; start++)
        {
            if (start == Starts)
            {
                before = GC.GetAllocatedBytesForCurrentThread();
            }

            using (work.Start())
            {
            }

            if (runs != start + 1)
            {
                Assert.Fail($"The work had run {runs} times after start {start + 1}.");
            }
        }

        // The thread pool may still make a thread or grow its queue, but nothing is allocated for each start.
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, Starts);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void What_the_work_throws_reaches_the_caller_and_the_next_start_is_clean(bool worthSharing)
    {
        bool fails = true;
        var work = new SideWork(() =>
        {
            if (fails)
            {
                throw new InvalidOperationException("A draw went missing.");
            }
        });

        var thrown = Assert.Throws<InvalidOperationException>(() => work.Start(worthSharing).Dispose());
        Assert.Equal("A draw went missing.", thrown.Message);

        fails = false;
        work.Start(worthSharing).Dispose();
    }
}
