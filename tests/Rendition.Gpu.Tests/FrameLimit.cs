using System.Diagnostics;

namespace Rendition.Gpu.Tests;

/// <summary>
/// How long a test draws frames while it waits for something read on another thread, such as a chunk's bake. Frames
/// alone can't say: 120 of them take a fraction of a second, and with other lanes busy the read may not even have started
/// by then. So the wait is given up only once both the frames and the time have run out.
/// </summary>
internal sealed class FrameLimit
{
    private const int Frames = 120;
    private static readonly TimeSpan Time = TimeSpan.FromSeconds(20);

    private readonly long _started = Stopwatch.GetTimestamp();
    private int _frames;

    /// <summary>Counts one more frame, and fails the test when the limit is reached.</summary>
    public void CountFrame(string stillWaitingFor)
    {
        _frames++;
        var waited = Stopwatch.GetElapsedTime(_started);
        if (_frames > Frames && waited > Time)
        {
            Assert.Fail($"{stillWaitingFor} after {_frames} frames and {waited.TotalSeconds:F0} seconds.");
        }
    }

    /// <summary>Renders the view until what's asked for is so, at least one frame.</summary>
    public static void RenderUntil(GpuFixture gpu, FrameView view, DrawItem[] draws, Func<bool> done, string stillWaitingFor)
    {
        var limit = new FrameLimit();
        do
        {
            limit.CountFrame(stillWaitingFor);
            gpu.Renderer.Render(view, draws);
        }
        while (!done());
    }

    /// <summary>Renders the view until the bakes of all its chunks are resident and fresh.</summary>
    public static void RenderUntilFresh(GpuFixture gpu, FrameView view, params DrawItem[] draws) => RenderUntil(
        gpu, view, draws, () => gpu.Renderer.Baking.LastFrame!.ChunkFresh.All(fresh => fresh), "A chunk's bake wasn't resident");
}
