using System.Diagnostics;
using System.Text;

namespace Super.Build.Tests;

/// <summary>
/// Runs a program to its end and keeps what it printed. A program that takes longer than its limit is stopped, and the
/// error holds its output and every process that was running, since a build that hangs says nothing by itself. The limit
/// must be under the five minutes after which CI stops a test run without saying why.
/// </summary>
internal static class CommandRun
{
    public static readonly TimeSpan DefaultLimit = TimeSpan.FromMinutes(4);

    // How long the output may stay open after the program has ended.
    private static readonly TimeSpan OutputGrace = TimeSpan.FromSeconds(10);

    public static (int ExitCode, string Output) Run(ProcessStartInfo start, TimeSpan limit)
    {
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;

        var printed = new StringBuilder();
        using var process = new Process { StartInfo = start };
        process.Start();
        var output = ReadLines(process.StandardOutput, printed);
        var errors = ReadLines(process.StandardError, printed);

        if (!process.WaitForExit(limit))
        {
            string running = Running();
            process.Kill(entireProcessTree: true);
            throw new TimeoutException(
                $"{start.FileName} {string.Join(' ', start.ArgumentList)} was still running after {limit}. It printed:\n{Read(printed)}\nRunning then:\n{running}");
        }

        // The output ends when every process that holds it has ended, and one the program left running, such as a
        // compiler server, may hold it for many minutes. The program's own output is in by then.
        var grace = Stopwatch.StartNew();
        if (!output.Join(OutputGrace) || !errors.Join(Remaining(OutputGrace, grace)))
        {
            Keep(printed, $"(A process that {start.FileName} started still holds its output. Running then:{Environment.NewLine}{Running()})");
        }

        return (process.ExitCode, Read(printed));
    }

    /// <summary>
    /// Keeps each line as it comes, on a thread of its own. <see cref="Process.BeginOutputReadLine"/> reads on the thread
    /// pool, which the tests of a busy machine can fill for longer than the grace, and then the output is lost.
    /// </summary>
    private static Thread ReadLines(StreamReader reader, StringBuilder printed)
    {
        var thread = new Thread(() =>
        {
            while (reader.ReadLine() is { } line)
            {
                Keep(printed, line);
            }
        })
        {
            IsBackground = true,
        };
        thread.Start();
        return thread;
    }

    private static TimeSpan Remaining(TimeSpan limit, Stopwatch since)
    {
        var left = limit - since.Elapsed;
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    private static void Keep(StringBuilder printed, string line)
    {
        lock (printed)
        {
            printed.AppendLine(line);
        }
    }

    private static string Read(StringBuilder printed)
    {
        lock (printed)
        {
            return printed.ToString();
        }
    }

    /// <summary>The running processes with their command lines, which say what a hung build was waiting for.</summary>
    private static string Running()
    {
        var list = OperatingSystem.IsWindows()
            ? new ProcessStartInfo("powershell", ["-NoProfile", "-Command",
                "Get-CimInstance Win32_Process | Where-Object CommandLine | ForEach-Object { \"$($_.ProcessId) (from $($_.ParentProcessId)) $($_.CommandLine)\" }"])
            : new ProcessStartInfo("ps", ["-axo", "pid,ppid,args"]);
        list.RedirectStandardOutput = true;
        using var process = Process.Start(list)!;
        var output = process.StandardOutput.ReadToEndAsync();
        if (output.Wait(TimeSpan.FromSeconds(30)))
        {
            return output.Result;
        }

        // A machine busy enough to hang a build can be too busy to start PowerShell. The names alone need no program.
        process.Kill(entireProcessTree: true);
        return "(The command lines took too long to list, so these are only the names.)\n" + Names();
    }

    private static string Names()
    {
        var names = new StringBuilder();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                names.AppendLine($"{process.Id} {process.ProcessName}");
            }
        }

        return names.ToString();
    }
}
