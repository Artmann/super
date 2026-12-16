namespace Rendition;

/// <summary>
/// The GPU stopped responding while the game ran, and its device is lost: the driver crashed or was reset. Nothing more
/// can be drawn with it. It is an <see cref="InvalidOperationException"/>, as the Vulkan error it carries was before.
/// </summary>
public sealed class GpuLostException() : InvalidOperationException("The GPU stopped responding on Vulkan.")
{
    /// <summary>Why Vulkan failed, as a phrase that fits in brackets in a sentence, for <see cref="BackendRecord.Reason"/>.</summary>
    public const string Reason = "its device was lost";
}
