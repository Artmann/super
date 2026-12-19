using System.Runtime.InteropServices;

namespace Super.Profiling;

/// <summary>
/// How long the calling thread has run on the CPU, as the system counts it. Unlike a stopwatch, it stops while the
/// thread sleeps, such as inside a GPU driver call that waits for the display. Null where the system can't say.
/// </summary>
internal static class ThreadCpuClock
{
    // clock_gettime's id for the calling thread's CPU time: CLOCK_THREAD_CPUTIME_ID.
    private const int MacThreadClock = 16;
    private const int LinuxThreadClock = 3;

    /// <summary>The calling thread's CPU time in milliseconds, or null where it can't be read.</summary>
    public static double? Milliseconds()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                return Windows();
            }

            if (OperatingSystem.IsMacOS())
            {
                return Unix(MacThreadClock);
            }

            if (OperatingSystem.IsLinux())
            {
                return Unix(LinuxThreadClock);
            }
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
        }

        return null;
    }

    private static double? Unix(int clock)
    {
        if (clock_gettime(clock, out var time) != 0)
        {
            return null;
        }

        return time.Seconds * 1000.0 + time.Nanoseconds / 1_000_000.0;
    }

    private static double? Windows()
    {
        if (!GetThreadTimes(GetCurrentThread(), out _, out _, out long kernel, out long user))
        {
            return null;
        }

        // Both count 100-nanosecond steps.
        return (kernel + user) / 10_000.0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TimeSpec
    {
        public long Seconds;
        public long Nanoseconds;
    }

    [DllImport("libc", EntryPoint = "clock_gettime")]
    private static extern int clock_gettime(int clock, out TimeSpec time);

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentThread();

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetThreadTimes(nint thread, out long creation, out long exit, out long kernel, out long user);
}
