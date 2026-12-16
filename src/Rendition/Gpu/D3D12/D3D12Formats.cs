using Silk.NET.DXGI;

namespace Rendition.Gpu.D3D12;

/// <summary>The one place the layer's formats and DXGI's cross, as <c>VulkanFormats</c> is on Vulkan.</summary>
internal static class D3D12Formats
{
    private static readonly Dictionary<GpuFormat, Format> Formats = new()
    {
        [GpuFormat.None] = Format.FormatUnknown,
        [GpuFormat.R8Unorm] = Format.FormatR8Unorm,
        [GpuFormat.R32Float] = Format.FormatR32Float,
        [GpuFormat.Rg16Float] = Format.FormatR16G16Float,
        [GpuFormat.Rgba8Unorm] = Format.FormatR8G8B8A8Unorm,
        [GpuFormat.Rgba8UnormSrgb] = Format.FormatR8G8B8A8UnormSrgb,
        [GpuFormat.Bgra8UnormSrgb] = Format.FormatB8G8R8A8UnormSrgb,
        [GpuFormat.Bgra8Unorm] = Format.FormatB8G8R8A8Unorm,
        [GpuFormat.Rg11b10Ufloat] = Format.FormatR11G11B10Float,
        [GpuFormat.Rgba16Float] = Format.FormatR16G16B16A16Float,
        [GpuFormat.Rgba32Float] = Format.FormatR32G32B32A32Float,
        [GpuFormat.Depth32Float] = Format.FormatD32Float,
        [GpuFormat.Bc4RUnorm] = Format.FormatBC4Unorm,
        [GpuFormat.Bc5RgUnorm] = Format.FormatBC5Unorm,
        [GpuFormat.Bc6hRgbUfloat] = Format.FormatBC6HUF16,
        [GpuFormat.Bc7RgbaUnorm] = Format.FormatBC7Unorm,
        [GpuFormat.Bc7RgbaUnormSrgb] = Format.FormatBC7UnormSrgb,
    };

    private static readonly Dictionary<Format, GpuFormat> Back = Formats.ToDictionary(pair => pair.Value, pair => pair.Key);

    /// <summary>The DXGI format a texture of <paramref name="format"/> is made with.</summary>
    public static Format ToDxgi(GpuFormat format) =>
        Formats.TryGetValue(format, out var dxgi) ? dxgi : throw new NotSupportedException($"Direct3D 12 has no format for {format}.");

    /// <summary>The layer's name for a DXGI format the backend made something with, such as the window's images.</summary>
    public static GpuFormat ToGpu(Format format) =>
        Back.TryGetValue(format, out var gpu) ? gpu : throw new NotSupportedException($"The GPU layer has no format for {format}.");
}
