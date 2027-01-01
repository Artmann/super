using Rendition;

namespace Super;

/// <summary>
/// What is known of a GPU that stopped responding while the game ran, for the game's own crash log or report. See
/// <see cref="GameOptions.OnGpuLost"/>.
/// </summary>
/// <param name="Gpu">The GPU that was lost, its driver's version and the backend that drew with it.</param>
/// <param name="Error">The error that ended the game, with the call that noticed it in its stack trace. The GPU may have failed some frames before.</param>
/// <param name="DriverReason">Why the driver says it was lost, such as <c>DXGI_ERROR_DEVICE_HUNG</c>, or null when it gives no reason, as on Vulkan.</param>
public sealed record GpuLoss(GpuInfo Gpu, GpuLostException Error, string? DriverReason)
{
    /// <summary>All of it but the stack trace in one line, for a log.</summary>
    public override string ToString()
    {
        string driver = Gpu.DriverVersion.Length == 0 ? "" : $", driver {Gpu.DriverVersion}";
        string reason = DriverReason is null ? "" : $", reason {DriverReason}";
        return $"{Error.Message} ({Error.Code}{reason}; {Gpu.Name}{driver})";
    }

    /// <summary>
    /// Tells the game, when it asked to be told. An error it throws is written to <paramref name="errors"/>, so the run
    /// still ends as it would have.
    /// </summary>
    internal void Tell(Action<GpuLoss>? listener, TextWriter errors)
    {
        try
        {
            listener?.Invoke(this);
        }
        catch (Exception e)
        {
            errors.WriteLine($"OnGpuLost failed: {e}");
        }
    }
}
