namespace Rendition.Gpu;

/// <summary>
/// How a device is doing, for the stats panel and for tests: the validation messages it has reported and the memory it
/// uses. A backend that can't tell, such as the browser's, leaves both at zero. See "Validation" in docs/design/gpu-layer.md.
/// </summary>
internal class GpuHealth
{
    /// <summary>What a device that can't tell reports.</summary>
    public static GpuHealth None { get; } = new();

    /// <summary>The validation warnings and errors so far. Always zero when validation is off.</summary>
    public virtual int ValidationErrors => 0;

    /// <summary>The device-local memory this process uses, how much the system lets it use, and the GPU's size.</summary>
    public virtual GpuMemoryBudget Memory => default;

    /// <summary>
    /// Why the driver says the device was lost, such as <c>DXGI_ERROR_DEVICE_HUNG</c>, or null while it isn't lost and
    /// on a backend that can't tell.
    /// </summary>
    public virtual string? LostReason => null;
}
