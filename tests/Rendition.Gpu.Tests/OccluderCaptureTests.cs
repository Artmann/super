using System.Numerics;
using Rendition.Passes;

namespace Rendition.Gpu.Tests;

// Which frames the depth is captured in, read from the commands recorded on a GPU that draws nothing.
public sealed class OccluderCaptureTests
{
    private static readonly OccluderCamera Perspective = Camera(Projection.PerspectiveInfiniteReversedZ(MathF.PI / 4f, 1f, 0.1f));
    private static readonly OccluderCamera Flat = Camera(Projection.OrthographicReversedZ(10f, 1f, 0.1f, 100f));

    [Fact]
    public void A_frame_seen_in_perspective_is_captured()
    {
        using var capture = Capture();

        Assert.NotNull(capture.Hiding(hides: true, cut: false, Perspective));
        Assert.Contains(Command.Dispatch, Recorded(capture));
    }

    [Fact]
    public void A_frame_seen_without_perspective_hides_nothing_and_is_not_captured()
    {
        using var capture = Capture();

        Assert.Null(capture.Hiding(hides: true, cut: false, Flat));
        Assert.Empty(Recorded(capture));
    }

    [Fact]
    public void A_frame_in_perspective_after_one_without_is_captured_again()
    {
        using var capture = Capture();
        capture.Hiding(hides: true, cut: false, Flat);
        Recorded(capture);

        Assert.NotNull(capture.Hiding(hides: true, cut: false, Perspective));
        Assert.Contains(Command.Dispatch, Recorded(capture));
    }

    private static OccluderCapture Capture()
    {
        var gpu = new CountingGpu();
        return new OccluderCapture(gpu, gpu.CreateSampler(default));
    }

    private static List<Command> Recorded(OccluderCapture capture)
    {
        var list = new CommandList();
        capture.Record(list);
        return CountingGpu.Commands(list.Words);
    }

    private static OccluderCamera Camera(Matrix4x4 projection) =>
        new(Matrix4x4.CreateLookAt(new Vector3(0f, 0f, 3f), Vector3.Zero, Vector3.UnitY) * projection, new Vector3(0f, 0f, 3f));
}
