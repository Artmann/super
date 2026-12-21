using Rendition.Gpu;

namespace Super.Tests.GpuLayer;

public class SurfaceReadbackTests
{
    // A blue pixel, then a red one, half transparent, as a BGRA image stores them.
    private static readonly byte[] Stored = [200, 10, 20, 128, 30, 40, 250, 0];

    [Fact]
    public void A_bgra_capture_reads_back_as_rgba_and_opaque()
    {
        byte[] expected = [20, 10, 200, 255, 250, 40, 30, 255];

        Assert.Equal(expected, GpuFormats.ToRgba(Stored, GpuFormat.Bgra8UnormSrgb));
        Assert.Equal(expected, GpuFormats.ToRgba(Stored, GpuFormat.Bgra8Unorm));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Every_pixel_of_a_long_row_reads_back(bool bgra)
    {
        // More pixels than are converted at a time, and a few left over.
        const int count = 67;
        var stored = new byte[count * 4];
        var expected = new byte[count * 4];
        for (int i = 0; i < count; i++)
        {
            (byte r, byte g, byte b) = ((byte)i, (byte)(i + 70), (byte)(i + 140));
            (bgra ? new[] { b, g, r, (byte)i } : [r, g, b, (byte)i]).CopyTo(stored, i * 4);
            new byte[] { r, g, b, 255 }.CopyTo(expected, i * 4);
        }

        Assert.Equal(expected, GpuFormats.ToRgba(stored, bgra ? GpuFormat.Bgra8UnormSrgb : GpuFormat.Rgba8UnormSrgb));
    }

    [Fact]
    public void An_rgba_capture_keeps_its_channels_and_reads_back_opaque()
    {
        Assert.Equal([200, 10, 20, 255, 30, 40, 250, 255], GpuFormats.ToRgba(Stored, GpuFormat.Rgba8UnormSrgb));
    }
}
