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
        process.OutputDataReceived += (_, line) => Keep(printed, line.Data);
        process.ErrorDataReceived += (_, line) => Keep(printed, line.Data);
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        if (!process.WaitForExit(limit))
        {
            string running = Running();
            process.Kill(entireProcessTree: true);
            throw new TimeoutException(
                $"{start.FileName} {string.Join(' ', start.ArgumentList)} was still running after {limit}. It printed:\n{Read(printed)}\nRunning then:\n{running}");
        }

        // The output ends when every process that holds it has ended, and one the program left running, such as a
        // compiler server, may hold it for many minutes. The program's own output is in by then.
        using var grace = new CancellationTokenSource(OutputGrace);
        try
        {
            process.WaitForExitAsync(grace.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            Keep(printed, $"(A process that {start.FileName} started still holds its output.)");
        }

        return (process.ExitCode, Read(printed));
    }

    private static void Keep(StringBuilder printed, string? line)
    {
        if (line is not null)
        {
            lock (printed)
            {
                printed.AppendLine(line);
            }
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
