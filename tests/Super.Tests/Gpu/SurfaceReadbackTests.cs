using Rendition.Gpu;
using Rendition.Gpu.Vulkan;

namespace Super.Tests.GpuLayer;

public class SurfaceReadbackTests
{
    // A blue pixel, then a red one, half transparent, as a BGRA image stores them.
    private static readonly byte[] Stored = [200, 10, 20, 128, 30, 40, 250, 0];

    [Fact]
    public void A_bgra_capture_reads_back_as_rgba_and_opaque()
    {
        byte[] expected = [20, 10, 200, 255, 250, 40, 30, 255];

        Assert.Equal(expected, SurfaceReadback.ToRgba(Stored, GpuFormat.Bgra8UnormSrgb));
        Assert.Equal(expected, SurfaceReadback.ToRgba(Stored, GpuFormat.Bgra8Unorm));
    }

    [Fact]
    public void An_rgba_capture_keeps_its_channels_and_reads_back_opaque()
    {
        Assert.Equal([200, 10, 20, 255, 30, 40, 250, 255], SurfaceReadback.ToRgba(Stored, GpuFormat.Rgba8UnormSrgb));
    }
}
