namespace Rendition.Gpu.D3D12;

/// <summary>How the backend says what failed once it has started, and what it can't do yet.</summary>
internal static class D3D12Errors
{
    // DXGI_ERROR_DEVICE_REMOVED, DXGI_ERROR_DEVICE_HUNG and DXGI_ERROR_DEVICE_RESET: the driver crashed, hung or was reset.
    private const int DeviceRemoved = unchecked((int)0x887A0005);
    private const int DeviceHung = unchecked((int)0x887A0006);
    private const int DeviceReset = unchecked((int)0x887A0007);

    /// <summary>What the backend can't do yet, in the words the renderer shows when it gets that far.</summary>
    public static NotSupportedException Unsupported(string doing) => new($"Direct3D 12 can't {doing} yet.");

    /// <summary>
    /// Throws saying what failed when <paramref name="result"/> is a failure: <see cref="GpuLostException"/> when the
    /// device is lost, as on Vulkan, so the game exits at once rather than waiting on it.
    /// </summary>
    public static void Check(int result, string doing)
    {
        if (result is DeviceRemoved or DeviceHung or DeviceReset)
        {
            throw new GpuLostException("Direct3D 12");
        }

        if (result < 0)
        {
            throw new InvalidOperationException($"Direct3D 12 couldn't {doing} (0x{result:X8}).");
        }
    }
}
