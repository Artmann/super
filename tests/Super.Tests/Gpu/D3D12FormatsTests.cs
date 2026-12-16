using Rendition.Gpu;
using Rendition.Gpu.D3D12;
using Silk.NET.DXGI;

namespace Super.Tests.GpuLayer;

public class D3D12FormatsTests
{
    [Fact]
    public void Every_gpu_format_maps_to_dxgi_and_back_to_itself()
    {
        foreach (var format in Enum.GetValues<GpuFormat>())
        {
            Assert.Equal(format, D3D12Formats.ToGpu(D3D12Formats.ToDxgi(format)));
        }
    }

    [Fact]
    public void The_window_formats_map_to_their_dxgi_formats()
    {
        Assert.Equal(Format.FormatB8G8R8A8UnormSrgb, D3D12Formats.ToDxgi(GpuFormat.Bgra8UnormSrgb));
        Assert.Equal(Format.FormatB8G8R8A8Unorm, D3D12Formats.ToDxgi(GpuFormat.Bgra8Unorm));
        Assert.Equal(Format.FormatR8G8B8A8UnormSrgb, D3D12Formats.ToDxgi(GpuFormat.Rgba8UnormSrgb));
    }

    [Fact]
    public void A_dxgi_format_the_layer_has_no_name_for_says_so()
    {
        var error = Assert.Throws<NotSupportedException>(() => D3D12Formats.ToGpu(Format.FormatR10G10B10A2Unorm));

        Assert.Equal("The GPU layer has no format for FormatR10G10B10A2Unorm.", error.Message);
    }
}
