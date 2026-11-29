namespace Rendition.Gpu;

/// <summary>Which GPU a <see cref="GpuDevice"/> runs on, and what it can do that another backend might not.</summary>
/// <param name="Info">The GPU's name, kind and memory.</param>
/// <param name="NoTraceReason">Why it can't trace rays, such as "no VK_KHR_ray_query", or null when it can. WebGPU never can.</param>
/// <param name="Multiview">
/// Whether a render pass can draw to a view of several layers, drawing each layer at once, as the cube captures do when
/// they can. WebGPU has no multiview, so there they draw a layer a pass.
/// </param>
/// <param name="StoresHalfFloats">
/// Whether compute shaders can write images of half floats in two channels, such as the probe atlases' Rg16Float depth,
/// as Vulkan's shaderStorageImageExtendedFormats allows. Without it the probe volume is bound but never written.
/// </param>
/// <param name="MaterialTable">
/// Whether every material's textures sit in one table the scene's shaders index, as Vulkan's bindless descriptors allow.
/// Without it, as on WebGPU, each material has a bind group of its own.
/// </param>
internal readonly record struct GpuAbilities(GpuInfo Info, string? NoTraceReason, bool Multiview, bool StoresHalfFloats, bool MaterialTable)
{
    /// <summary>Whether the device can trace rays, for baking light, ray-traced shadows and the probes' rays.</summary>
    public bool CanTrace => NoTraceReason is null;
}
