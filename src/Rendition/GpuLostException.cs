namespace Rendition;

/// <summary>
/// The GPU stopped responding while the game ran, and its device is lost: the driver crashed or was reset. Nothing more
/// can be drawn with it. It is an <see cref="InvalidOperationException"/>, as the error it carries was before.
/// </summary>
/// <param name="backend">The backend that lost its device, such as "Vulkan" or "Direct3D 12".</param>
/// <param name="code">The error the backend gave. See <see cref="Code"/>.</param>
public sealed class GpuLostException(string backend = "Vulkan", string code = "VK_ERROR_DEVICE_LOST")
    : InvalidOperationException($"The GPU stopped responding on {backend}.")
{
    /// <summary>Why Vulkan failed, as a phrase that fits in brackets in a sentence, for <see cref="BackendRecord.Reason"/>.</summary>
    public const string Reason = "its device was lost";

    /// <summary>
    /// The error that said the device is lost, by the name its backend gives it: <c>VK_ERROR_DEVICE_LOST</c>, or
    /// <c>DXGI_ERROR_DEVICE_REMOVED</c>, <c>DXGI_ERROR_DEVICE_HUNG</c> or <c>DXGI_ERROR_DEVICE_RESET</c>.
    /// </summary>
    public string Code { get; } = code;
}
