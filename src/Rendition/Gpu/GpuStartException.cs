namespace Rendition.Gpu;

/// <summary>
/// A backend couldn't start on this machine: no instance, device or surface, or a GPU below what the backend needs.
/// Under <see cref="GpuBackend.Auto"/> the renderer tries the next backend; a backend asked for by name throws it on.
/// It is an <see cref="InvalidOperationException"/>, as the Vulkan errors it carries were before.
/// </summary>
internal sealed class GpuStartException(string reason, Exception? inner = null) : InvalidOperationException(reason, inner);
