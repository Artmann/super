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
    /// The renderer's stores on the backend that starts, and the window's surface, which is part of starting: a backend
    /// that can't make it hands over to the next. A device made outside the renderer, such as the browser's, is used as
    /// it is.
    /// </summary>
    public static (SceneStores Stores, GpuSurface Window) StartStores(RendererOptions options)
    {
        if (options.Surface.Start is not null || OperatingSystem.IsBrowser())
        {
            var stores = new SceneStores(options);
            return (stores, Surface(stores, options));
        }

        return Start(options.Backend, OperatingSystem.IsWindows(), options.History, backend => backend switch
        {
            GpuBackend.Direct3D12 => StoresOn(options, D3D12Start.Make(options, options.Surface.Win32Window)),
            _ => OnVulkan(options, stores => Surface(stores, options)),
        }, Console.Error.WriteLine).Start;
    }

    /// <summary>The window's surface on the stores' device, with the frames in flight and the options' size.</summary>
    private static GpuSurface Surface(SceneStores stores, RendererOptions options) =>
        stores.CreateSurface(FrameRing.Count, (options.Width, options.Height, stores.Settings.Vsync));

    // The stores on a device started here, and its surface. When they fail, nothing owns the device or its surface yet,
    // so they go here, the surface first, as it uses the device.
    private static (SceneStores, GpuSurface) StoresOn(RendererOptions options, GpuStart start)
    {
        try
        {
            var stores = new SceneStores(options, start);
            return (stores, Surface(stores, options));
        }
        catch
        {
            start.Unclaimed?.Dispose();
            start.Device.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Vulkan's stores, and the window's swapchain from <paramref name="surface"/>. A Vulkan call that fails while the
    /// swapchain is made, as when an overlay hooks Vulkan badly, counts as Vulkan not starting, as one that fails while
    /// its device is made does, so <see cref="GpuBackend.Auto"/> moves on; the stores and the device go first.
    /// </summary>
    internal static (SceneStores Stores, GpuSurface Window) OnVulkan(RendererOptions options, Func<SceneStores, GpuSurface> surface)
    {
        var stores = new SceneStores(options);
        try
        {
            return (stores, surface(stores));
        }
        catch (InvalidOperationException e)
        {
            stores.Tracing?.Dispose();
            stores.DisposeStores();
            stores.Vulkan?.Context.Dispose();
            throw new GpuStartException($"The window's swapchain couldn't be made: {e.Message}", e);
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
    /// which is taken away again when Vulkan can't start or throws. Direct3D 12 put first marks its start too, and when that mark
    /// is left behind, by a crash or by any exception other than one that falls back, the next start goes back to Vulkan
    /// first, with a line saying so.
    /// </remarks>
    public static GpuStartResult<T> Start<T>(GpuBackend asked, bool isWindows, BackendHistory? history, Func<GpuBackend, T> make, Action<string> log)
    {
        var order = GpuChoice.Order(asked, isWindows, history?.Record, history?.Driver);
        var remembered = Remembered(asked, isWindows, history, log);
        var failed = new List<(GpuBackend Backend, Exception Error)>();
        foreach (var backend in order)
        {
            try
            {
                Mark(history, backend, order.Length > 1, remembered is not null);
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
            catch
            {
                // Thrown rather than crashed, so this run lives to say why, and Vulkan's mark would blame it wrongly. A
                // Direct3D 12 start keeps its mark, which only a remembered one has, so the next start tries Vulkan
                // again rather than a Direct3D 12 that throws on every start.
                if (backend != GpuBackend.Direct3D12)
                {
                    history?.Unmark();
                }

                throw;
            }
        }

        throw new GpuStartException(
            string.Join(" ", failed.Select(f => $"{GpuBackends.Title(f.Backend)} couldn't start ({Reason(f.Error)}).")), failed[0].Error);
    }

    /// <summary>
    /// Marks <paramref name="backend"/>'s start in <paramref name="history"/>: Vulkan whenever it has a fallback, and
    /// Direct3D 12 only when the record put it first.
    /// </summary>
    private static void Mark(BackendHistory? history, GpuBackend backend, bool hasFallback, bool remembered)
    {
        if (hasFallback && (backend == GpuBackend.Vulkan || remembered))
        {
            history?.MarkStarting(backend);
        }
    }

    /// <summary>
    /// The record that puts Direct3D 12 first, or null, saying in a line to <paramref name="log"/> why the order isn't
    /// the usual one: Vulkan failed here before, or Direct3D 12 crashed too, so Vulkan is tried again.
    /// </summary>
    private static BackendRecord? Remembered(GpuBackend asked, bool isWindows, BackendHistory? history, Action<string> log)
    {
        var remembered = GpuChoice.Remembered(asked, isWindows, history?.Record, history?.Driver);
        if (remembered is not null)
        {
            log($"Vulkan failed on this GPU last time ({remembered.Reason}), so this run draws with Direct3D 12.");
        }
        else if (GpuChoice.Retried(asked, isWindows, history?.Record, history?.Driver) is not null)
        {
            log("Direct3D 12 stopped before it had drawn for 5 seconds last time, after Vulkan had failed on this GPU, so this run tries Vulkan again.");
        }

        return remembered;
    }

    /// <summary>A failure's message without its full stop, to sit inside brackets in a sentence.</summary>
    private static string Reason(Exception error) => error.Message.TrimEnd('.');
}
