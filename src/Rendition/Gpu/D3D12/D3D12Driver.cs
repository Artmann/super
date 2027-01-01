using Silk.NET.Core.Native;
using Silk.NET.DXGI;

namespace Rendition.Gpu.D3D12;

/// <summary>
/// Which GPU and driver this machine has, asked of DXGI without making a device or loading Vulkan, so the crash record
/// can be compared before the window opens.
/// </summary>
internal static unsafe class D3D12Driver
{
    /// <summary>
    /// The name and driver version of the GPU that Windows ranks fastest, leaving out software devices, which is the
    /// one Direct3D 12 starts on and, almost always, the one Vulkan picks. Null when DXGI can't say.
    /// </summary>
    public static GpuDriver? Fastest()
    {
        try
        {
            using var dxgi = DXGI.GetApi(null);
            if (dxgi.CreateDXGIFactory2(0, out ComPtr<IDXGIFactory6> factory) < 0)
            {
                return null;
            }

            try
            {
                return FirstHardware(factory);
            }
            finally
            {
                factory.Dispose();
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    /// <summary>The GPU's name, as its driver gives it.</summary>
    public static string Name(in AdapterDesc1 desc)
    {
        fixed (char* chars = desc.Description)
        {
            return new string(chars);
        }
    }

    /// <summary>The version of the GPU's driver, such as <c>32.0.15.6094</c>, or null when DXGI can't say.</summary>
    public static string? DriverVersion(ComPtr<IDXGIAdapter1> adapter)
    {
        // DXGI gives it only through this old check, as four 16-bit parts.
        Guid device = IDXGIDevice.Guid;
        long version = 0;
        return adapter.CheckInterfaceSupport(&device, &version) < 0 ? null : Version(version);
    }

    private static GpuDriver? FirstHardware(ComPtr<IDXGIFactory6> factory)
    {
        for (uint i = 0; factory.EnumAdapterByGpuPreference(i, GpuPreference.HighPerformance, out ComPtr<IDXGIAdapter1> adapter) >= 0; i++)
        {
            try
            {
                AdapterDesc1 desc = default;
                if (adapter.GetDesc1(&desc) < 0 || (desc.Flags & (uint)AdapterFlag.Software) != 0)
                {
                    continue;
                }

                return DriverVersion(adapter) is { } version ? new GpuDriver(Name(desc), version) : null;
            }
            finally
            {
                adapter.Dispose();
            }
        }

        return null;
    }

    private static string Version(long version) =>
        $"{(version >> 48) & 0xFFFF}.{(version >> 32) & 0xFFFF}.{(version >> 16) & 0xFFFF}.{version & 0xFFFF}";
}
