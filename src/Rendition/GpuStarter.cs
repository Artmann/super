using Rendition.Gpu;
using Rendition.Gpu.D3D12;

namespace Rendition;

/// <summary>The backend the renderer started on, and what starting it made.</summary>
internal sealed record GpuStartResult<T>(GpuBackend Backend, T Start);

/// <summary>
/// Starts the renderer's device on the first backend in <see cref="GpuChoice.Order"/> that starts, and says in one line
/// why it moved on from one that didn't. The one place outside the backends that names both backends' devices.
/// </summary>
internal static class GpuStarter
{
    /// <summary>
    /// The renderer's stores on the backend that starts. A device made outside the renderer, such as the browser's, is
    /// used as it is.
    /// </summary>
    public static SceneStores StartStores(RendererOptions options)
    {
        if (options.Surface.Start is not null || OperatingSystem.IsBrowser())
        {
            return new SceneStores(options);
        }

        return Start(options.Backend, OperatingSystem.IsWindows(), options.History, backend => backend switch
        {
            GpuBackend.Direct3D12 => StoresOn(options, D3D12Start.Make(options, options.Surface.Win32Window)),
            _ => new SceneStores(options),
        }, Console.Error.WriteLine).Start;
    }

    // The stores on a device started here. When they fail, nothing owns the device or its surface yet, so they go here,
    // the surface first, as it uses the device.
    private static SceneStores StoresOn(RendererOptions options, GpuStart start)
    {
        try
        {
            return new SceneStores(options, start);
        }
        catch
        {
            start.Unclaimed?.Dispose();
            start.Device.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Tries each backend in order with <paramref name="make"/>. A backend that can't start (its library is missing, or it
    /// throws <see cref="GpuStartException"/>) hands over to the next, and once one starts, each that didn't gets a line
    /// to <paramref name="log"/> saying why. A backend asked for by name has no next, so its failure is thrown as it is;
    /// when every backend fails, the exception names each one's reason.
    /// </summary>
    /// <remarks>
    /// With a <paramref name="history"/> under <see cref="GpuBackend.Auto"/> on Windows, Vulkan failing on this GPU and
    /// driver before puts Direct3D 12 first, with a line saying so, and starting on Vulkan first writes the start mark,
    /// which is taken away again when Vulkan can't start.
    /// </remarks>
    public static GpuStartResult<T> Start<T>(GpuBackend asked, bool isWindows, BackendHistory? history, Func<GpuBackend, T> make, Action<string> log)
    {
        var order = GpuChoice.Order(asked, isWindows, history?.Record, history?.Driver);
        if (GpuChoice.Remembered(asked, isWindows, history?.Record, history?.Driver) is { } record)
        {
            log($"Vulkan failed on this GPU last time ({record.Reason}), so this run draws with Direct3D 12.");
        }

        var failed = new List<(GpuBackend Backend, Exception Error)>();
        foreach (var backend in order)
        {
            try
            {
                if (backend == GpuBackend.Vulkan && order.Length > 1)
                {
                    history?.MarkStarting();
                }

                var start = make(backend);
                foreach (var (failedBackend, error) in failed)
                {
                    log($"{GpuBackends.Title(failedBackend)} couldn't start ({Reason(error)}), so this run draws with {GpuBackends.Title(backend)}.");
                }

                return new GpuStartResult<T>(backend, start);
            }
            catch (Exception e) when (e is DllNotFoundException or GpuStartException && order.Length > 1)
            {
                history?.Unmark();
                failed.Add((backend, e));
            }
        }

        throw new GpuStartException(
            string.Join(" ", failed.Select(f => $"{GpuBackends.Title(f.Backend)} couldn't start ({Reason(f.Error)}).")), failed[0].Error);
    }

    /// <summary>A failure's message without its full stop, to sit inside brackets in a sentence.</summary>
    private static string Reason(Exception error) => error.Message.TrimEnd('.');
}
