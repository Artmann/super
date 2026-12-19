namespace Rendition.Gpu;

/// <summary>Which GPU a <see cref="GpuDevice"/> runs on, and what it can do that another backend might not.</summary>
/// <param name="Info">The GPU's name, kind and memory.</param>
/// <param name="NoTraceReason">Why it can't trace rays, such as "no VK_KHR_ray_query", or null when it can. WebGPU never can.</param>
/// <param name="Multiview">
/// Whether a render pass can draw to a view of several layers, drawing each layer at once, as the cube captures do when
/// they can. WebGPU has no multiview, so there they draw a layer a pass.
/// </param>
/// <param name="HalfFloatPairs">
/// The format a compute shader writes two half floats a texel in, such as the probe atlases' depth: Rg16Float on Vulkan
/// with shaderStorageImageExtendedFormats, Rgba16Float on WebGPU, which writes no two-channel half floats without
/// texture-formats-tier1, or null on a GPU that can do neither, where the probe volume is bound but never written.
/// </param>
/// <param name="MaterialTable">
/// Whether every material's textures sit in one table the scene's shaders index, as Vulkan's bindless descriptors allow.
/// Without it, as on WebGPU, each material has a bind group of its own.
/// </param>
internal readonly record struct GpuAbilities(GpuInfo Info, string? NoTraceReason, bool Multiview, GpuFormat? HalfFloatPairs, bool MaterialTable)
{
    /// <summary>Whether the device can trace rays, for baking light, ray-traced shadows and the probes' rays.</summary>
    public bool CanTrace => NoTraceReason is null;

    /// <summary>
    /// Whether an indirect draw can start past the first copy, as Vulkan's drawIndirectFirstInstance allows, so placed
    /// copies can be culled and simplified on the GPU. WebGPU's is an optional feature the page doesn't ask for.
    /// </summary>
    public bool IndirectFirstInstance { get; init; }

    /// <summary>
    /// The format a colour target of light without alpha is drawn into, such as the ambient occlusion's bounce:
    /// Rg11b10Ufloat, half the size of Rgba16Float, or Rgba16Float on WebGPU without rg11b10ufloat-renderable.
    /// </summary>
    public GpuFormat LightTargetFormat { get; init; } = GpuFormat.Rg11b10Ufloat;
}
