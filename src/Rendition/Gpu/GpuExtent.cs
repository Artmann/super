namespace Rendition.Gpu;

/// <summary>An image's size in texels, as WebGPU's <c>GPUExtent3D</c> gives it for a single layer.</summary>
internal readonly record struct GpuExtent(uint Width, uint Height);
