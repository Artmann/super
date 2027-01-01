namespace Rendition.Gpu.D3D12;

/// <summary>How the backend says what failed once it has started, and what it can't do yet.</summary>
internal static class D3D12Errors
{
    // DXGI_ERROR_DEVICE_REMOVED, DXGI_ERROR_DEVICE_HUNG and DXGI_ERROR_DEVICE_RESET: the driver crashed, hung or was reset.
    private const int DeviceRemoved = unchecked((int)0x887A0005);
    private const int DeviceHung = unchecked((int)0x887A0006);
    private const int DeviceReset = unchecked((int)0x887A0007);

    // What else Windows can give as the reason a device was removed.
    private const int DriverInternalError = unchecked((int)0x887A0020);
    private const int InvalidCall = unchecked((int)0x887A0001);
    private const int OutOfMemory = unchecked((int)0x8007000E);

    /// <summary>What the backend can't do yet, in the words the renderer shows when it gets that far.</summary>
    public static NotSupportedException Unsupported(string doing) => new($"Direct3D 12 can't {doing} yet.");

    /// <summary>
    /// The name Windows gives why a device was lost, as <c>GetDeviceRemovedReason</c> answers it, its number when it's
    /// one of no name here, or null when <paramref name="result"/> says the device is fine.
    /// </summary>
    public static string? LostReason(int result) => result >= 0 ? null : Name(result);

    private static string Name(int result) => result switch
    {
        DeviceRemoved => "DXGI_ERROR_DEVICE_REMOVED",
        DeviceHung => "DXGI_ERROR_DEVICE_HUNG",
        DeviceReset => "DXGI_ERROR_DEVICE_RESET",
        DriverInternalError => "DXGI_ERROR_DRIVER_INTERNAL_ERROR",
        InvalidCall => "DXGI_ERROR_INVALID_CALL",
        OutOfMemory => "E_OUTOFMEMORY",
        _ => $"0x{result:X8}",
    };

    /// <summary>
    /// Throws saying what failed when <paramref name="result"/> is a failure: <see cref="GpuLostException"/> when the
    /// device is lost, as on Vulkan, so the game exits at once rather than waiting on it.
    /// </summary>
    public static void Check(int result, string doing)
    {
        if (result is DeviceRemoved or DeviceHung or DeviceReset)
        {
            throw new GpuLostException("Direct3D 12", Name(result));
        }

        if (result < 0)
        {
            throw new InvalidOperationException($"Direct3D 12 couldn't {doing} (0x{result:X8}).");
        }
    }
}
