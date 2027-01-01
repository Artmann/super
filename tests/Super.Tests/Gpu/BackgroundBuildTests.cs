using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Rendition;
using Rendition.Gpu;

namespace Super.Tests.GpuLayer;

/// <summary>Pipelines are built on other threads while the renderer starts, and the first draw takes what they made.</summary>
public class BackgroundBuildTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    [Fact]
    public void A_build_no_thread_has_started_is_made_by_the_thread_that_needs_it_and_only_once()
    {
        var madeOn = new List<int>();
        var build = new BackgroundBuild<int>("a thing", () =>
        {
            madeOn.Add(Environment.CurrentManagedThreadId);
            return 7;
        });

        Assert.Equal(7, build.Result);
        build.Run();

        Assert.Equal(7, build.Result);
        Assert.Equal([Environment.CurrentManagedThreadId], madeOn);
    }

    [Fact]
    public void A_thread_that_needs_a_running_build_gets_what_that_build_makes()
    {
        using var running = new RunningBuild();

        Assert.Equal(1, running.FinishDuring(() => running.Build.Result));
        Assert.Equal(1, running.Made);
    }

    [Fact]
    public void A_build_dropped_before_it_starts_is_never_made()
    {
        int made = 0;
        var build = new BackgroundBuild<int>("a thing", () => ++made);

        Assert.Equal(0, build.Drop());
        build.Run();

        Assert.Equal(0, made);
    }

    [Fact]
    public void Dropping_a_running_build_waits_for_it_and_gives_its_result_to_free_once()
    {
        using var running = new RunningBuild();

        Assert.Equal(1, running.FinishDuring(running.Build.Drop));
        Assert.Equal(0, running.Build.Drop());
    }

    [Fact]
    public void A_failed_build_says_what_it_was_each_time_it_is_needed()
    {
        var build = new BackgroundBuild<int>("the pipeline of broken.frag", () => throw new InvalidOperationException("Out of memory."));
        build.Run();

        for (int i = 0; i < 2; i++)
        {
            var error = Assert.Throws<InvalidOperationException>(() => build.Result);
            Assert.Equal("Couldn't build the pipeline of broken.frag: Out of memory.", error.Message);
        }
    }

    // The game's window catches this type to remember that Vulkan failed on the GPU.
    [Fact]
    public void A_build_that_lost_the_gpu_throws_that_error_itself()
    {
        var build = new BackgroundBuild<int>("a thing", () => throw new GpuLostException());
        build.Run();

        Assert.Throws<GpuLostException>(() => build.Result);
    }

    // A game writes the trace to its crash report, to show which call noticed.
    [Fact]
    public void A_build_that_lost_the_gpu_keeps_the_trace_of_the_call_that_noticed_each_time()
    {
        var build = new BackgroundBuild<int>("a thing", LoseTheGpu);
        build.Run();

        for (int i = 0; i < 2; i++)
        {
            var error = Assert.Throws<GpuLostException>(() => build.Result);
            Assert.Contains(nameof(LoseTheGpu), error.StackTrace, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Builds_run_side_by_side_but_on_no_more_threads_than_allowed()
    {
        using var together = new Barrier(2);
        using var left = new CountdownEvent(20);
        var threads = new ConcurrentDictionary<int, bool>();
        bool met = true;
        using var builds = new BackgroundBuilds(2, Patience);

        for (int i = 0; i < 20; i++)
        {
            builds.Add(() =>
            {
                threads[Environment.CurrentManagedThreadId] = true;
                // Only passes when two builds run at once.
                met &= together.SignalAndWait(Patience);
                left.Signal();
            });
        }

        Assert.True(left.Wait(Patience), $"{left.CurrentCount} builds never ran.");
        Assert.True(met, "A build ran alone.");
        Assert.Equal(2, threads.Count);
    }

    [Fact]
    public void A_build_added_after_the_threads_have_ended_still_runs()
    {
        using var builds = new BackgroundBuilds(2, TimeSpan.Zero);
        for (int i = 0; i < 200; i++)
        {
            using var ran = new ManualResetEventSlim();
            builds.Add(ran.Set);
            Assert.True(ran.Wait(Patience), $"Build {i} never ran.");
        }
    }

    [Fact]
    public void Disposing_waits_for_the_running_build_and_drops_the_rest()
    {
        using var running = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var ran = new ConcurrentQueue<string>();
        var builds = new BackgroundBuilds(1);
        builds.Add(() =>
        {
            running.Set();
            release.Wait(Patience);
            ran.Enqueue("first");
        });
        builds.Add(() => ran.Enqueue("second"));
        Assert.True(running.Wait(Patience));

        var disposing = new Thread(builds.Dispose);
        disposing.Start();
        // It stops to wait for the running build once it has dropped the other.
        Assert.True(SpinWait.SpinUntil(() => disposing.ThreadState.HasFlag(ThreadState.WaitSleepJoin), Patience));
        Assert.Empty(ran);

        release.Set();

        Assert.True(disposing.Join(Patience));
        Assert.Equal(["first"], ran);
        builds.Add(() => ran.Enqueue("third"));
        Assert.Equal(["first"], ran);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int LoseTheGpu() => throw new GpuLostException();

    /// <summary>A build that another thread is in the middle of, until <see cref="FinishDuring"/>.</summary>
    private sealed class RunningBuild : IDisposable
    {
        private readonly ManualResetEventSlim _started = new();
        private readonly ManualResetEventSlim _release = new();
        private readonly Task _run;

        public RunningBuild()
        {
            Build = new BackgroundBuild<int>("a thing", () =>
            {
                _started.Set();
                Assert.True(_release.Wait(Patience));
                return ++Made;
            });
            _run = Task.Run(Build.Run);
            Assert.True(_started.Wait(Patience));
        }

        public BackgroundBuild<int> Build { get; }

        public int Made { get; private set; }

        /// <summary>What <paramref name="ask"/> returns when the build finishes only once that has stopped to wait, or has returned.</summary>
        public int FinishDuring(Func<int> ask)
        {
            int answer = -1;
            var asking = new Thread(() => answer = ask());
            asking.Start();
            Assert.True(SpinWait.SpinUntil(
                () => (asking.ThreadState & (ThreadState.WaitSleepJoin | ThreadState.Stopped)) != 0, Patience));
            _release.Set();
            Assert.True(asking.Join(Patience));
            return answer;
        }

        public void Dispose()
        {
            _release.Set();
            _run.Wait(Patience);
            _started.Dispose();
            _release.Dispose();
        }
    }
}
