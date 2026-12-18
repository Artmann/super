using System.Diagnostics;

namespace Super.Build.Tests;

/// <summary>A program the build tests start can't hang them, and what it printed is kept when it's stopped.</summary>
[Trait("Speed", "Slow")]
public sealed class CommandRunTests
{
    [Fact]
    public void Returns_the_exit_code_and_both_outputs()
    {
        var (exitCode, output) = CommandRun.Run(Shell("echo out&& echo err>&2&& exit 3", "echo out; echo err >&2; exit 3"), CommandRun.DefaultLimit);

        Assert.Equal(3, exitCode);
        Assert.Equal(["err", "out"], output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Order());
    }

    [Fact]
    public void A_program_over_its_limit_is_stopped_and_the_error_has_its_output_and_the_processes()
    {
        var start = Shell("echo started&& ping -n 120 127.0.0.1", "echo started; sleep 120; true");
        var watch = Stopwatch.StartNew();

        var error = Assert.Throws<TimeoutException>(() => CommandRun.Run(start, TimeSpan.FromSeconds(2)));

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(100), $"It took {watch.Elapsed}.");
        Assert.Contains("was still running after 00:00:02", error.Message);
        Assert.Contains("It printed:\nstarted", error.Message);
        Assert.Contains(OperatingSystem.IsWindows() ? "ping" : "sleep 120", error.Message[error.Message.IndexOf("Running then:", StringComparison.Ordinal)..], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_process_left_running_does_not_hold_up_the_result()
    {
        // The second process inherits the output and outlives the first.
        var start = Shell("echo done&& start /b ping -n 120 127.0.0.1 >&2", "echo done; sleep 120 &");
        var watch = Stopwatch.StartNew();

        var (exitCode, output) = CommandRun.Run(start, CommandRun.DefaultLimit);

        Assert.Equal(0, exitCode);
        // The two outputs are read side by side, so either may come first.
        Assert.Contains("done", output);
        Assert.Contains("still holds its output", output);
        // The list of what was running names the process that holds it.
        Assert.Contains(OperatingSystem.IsWindows() ? "ping" : "sleep 120", output[output.IndexOf("Running then:", StringComparison.Ordinal)..], StringComparison.OrdinalIgnoreCase);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(100), $"It took {watch.Elapsed}.");
    }

    private static ProcessStartInfo Shell(string windows, string unix)
    {
        return OperatingSystem.IsWindows()
            ? new ProcessStartInfo("cmd.exe") { Arguments = $"/d /c \"{windows}\"" }
            : new ProcessStartInfo("/bin/sh", ["-c", unix]);
    }
}

/// <summary>Fills the thread pool, which every test in the process shares, so it runs by itself.</summary>
[Collection(nameof(FullThreadPool))]
[Trait("Speed", "Slow")]
public sealed class CommandRunThreadPoolTests
{
    [Fact]
    public async Task The_output_is_read_while_the_thread_pool_is_full()
    {
        using var release = new ManualResetEventSlim();
        // The pool adds a thread or two a second, so this many keep it full for far longer than the output may take. They
        // go in the queue every thread shares, or what the command queues after them could run first.
        int started = 0;
        var blocked = Enumerable.Range(0, 500).Select(_ => Task.Factory.StartNew(() =>
        {
            Interlocked.Increment(ref started);
            release.Wait();
        }, CancellationToken.None, TaskCreationOptions.PreferFairness, TaskScheduler.Default)).ToArray();
        try
        {
            Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref started) >= Environment.ProcessorCount - 1, TimeSpan.FromSeconds(30)));
            // Called from a thread outside the pool, or what it queues could go first on the caller's own queue.
            var start = new ProcessStartInfo("dotnet", ["--version"]);
            (int ExitCode, string Output) result = default;
            var caller = new Thread(() => result = CommandRun.Run(start, CommandRun.DefaultLimit));
            caller.Start();
            caller.Join();
            var (exitCode, output) = result;

            Assert.Equal(0, exitCode);
            Assert.Matches(@"^\d+\.\d+\.\d+", output);
            Assert.DoesNotContain("still holds its output", output);
        }
        finally
        {
            release.Set();
            await Task.WhenAll(blocked);
        }
    }
}

[CollectionDefinition(nameof(FullThreadPool), DisableParallelization = true)]
public sealed class FullThreadPool;
