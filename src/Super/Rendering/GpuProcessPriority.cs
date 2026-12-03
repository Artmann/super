using System.Runtime.InteropServices;

namespace Super;

/// <summary>
/// The priority Windows' GPU scheduler gives the whole process's work. Unlike a Vulkan queue's global priority, which
/// drivers such as NVIDIA's refuse a process without special rights, Windows lets any process raise its own to high.
/// </summary>
internal static class GpuProcessPriority
{
    // D3DKMT_SCHEDULINGPRIORITYCLASS: idle, below normal, normal, above normal, high, realtime.
    internal const int Normal = 2;
    internal const int High = 4;

    /// <summary>Raises the process's GPU priority to high on Windows. Returns whether Windows took it; elsewhere false.</summary>
    public static bool Raise() => Set(High);

    /// <summary>Sets the process's GPU priority class on Windows. Returns whether Windows took it; elsewhere false.</summary>
    internal static bool Set(int priority) =>
        OperatingSystem.IsWindows() && D3DKMTSetProcessSchedulingPriorityClass(CurrentProcess, priority) == 0;

    /// <summary>The process's GPU priority class on Windows, or null elsewhere or when Windows won't say.</summary>
    internal static int? Current() =>
        OperatingSystem.IsWindows() && D3DKMTGetProcessSchedulingPriorityClass(CurrentProcess, out int priority) == 0
            ? priority
            : null;

    // GetCurrentProcess's handle, which always means this process and needs no closing.
    private static readonly nint CurrentProcess = -1;

    [DllImport("gdi32.dll")]
    private static extern int D3DKMTSetProcessSchedulingPriorityClass(nint process, int priority);

    [DllImport("gdi32.dll")]
    private static extern int D3DKMTGetProcessSchedulingPriorityClass(nint process, out int priority);
}
