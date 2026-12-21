using System.Diagnostics;
using Rendition;

namespace Super.Tests;

public class LiveRecordingTests
{
    // Only reached when a write blocks that shouldn't, so the test fails rather than hangs.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    [Fact]
    public void Pictures_are_taken_in_the_order_they_were_drawn_once_read_back()
    {
        var pending = new PendingPictures();
        FrameCapture first = new(), second = new();
        pending.Add(first);
        pending.Add(second);

        second.Complete(new byte[4], 1, 1);
        Assert.Null(pending.TakeReady());

        first.Complete(new byte[4], 1, 1);
        Assert.Same(first, pending.TakeReady());
        Assert.Same(second, pending.TakeReady());
        Assert.Null(pending.TakeReady());
    }

    [Fact]
    public void A_picture_left_to_the_next_frame_counts_for_both()
    {
        var pending = new PendingPictures();
        var picture = new FrameCapture();
        pending.Add(picture);
        pending.Add(picture);
        picture.Complete(new byte[4], 1, 1);

        Assert.Same(picture, pending.TakeReady());
        Assert.Same(picture, pending.TakeReady());
        Assert.Null(pending.TakeReady());
    }

    [Fact]
    public void The_writer_writes_every_frame_in_order_and_closes_the_stream()
    {
        var stream = new KeptStream();
        var writer = new FrameWriter(stream);
        byte[] sent = [.. Enumerable.Range(0, FrameWriter.MostWaiting * 4).Select(i => (byte)i)];
        foreach (byte frame in sent)
        {
            writer.Write([frame]);
        }

        writer.Finish();

        Assert.Equal(sent, stream.ToArray());
        Assert.True(stream.Closed);
    }

    [Fact]
    public async Task The_game_does_not_wait_for_a_stream_that_is_busy()
    {
        var gate = new ManualResetEventSlim();
        var stream = new KeptStream { Gate = gate };
        var writer = new FrameWriter(stream);

        // Would never end if it wrote on the calling thread, as nothing has opened the gate yet.
        await Task.Run(() =>
        {
            writer.Write([1]);
            writer.Write([2]);
        }).WaitAsync(Patience);
        gate.Set();
        writer.Finish();

        Assert.Equal([1, 2], stream.ToArray());
    }

    [Fact]
    public async Task Frames_after_the_stream_breaks_are_dropped_without_waiting()
    {
        var stream = new KeptStream { Failure = new IOException("The pipe has been ended.") };
        var writer = new FrameWriter(stream);

        await WriteMoreThanFit(writer);
        writer.Finish();

        Assert.Empty(stream.ToArray());
        Assert.True(stream.Closed);
    }

    [Fact]
    public async Task An_unexpected_failure_to_write_is_thrown_at_the_end_and_never_blocks_the_game()
    {
        var failure = new NotSupportedException("No writing here.");
        var stream = new KeptStream { Failure = failure };
        var writer = new FrameWriter(stream);

        await WriteMoreThanFit(writer);

        var thrown = Assert.Throws<InvalidOperationException>(writer.Finish);
        Assert.Equal("Couldn't write the video's frames: No writing here.", thrown.Message);
        Assert.Same(failure, thrown.InnerException);
        Assert.True(stream.Closed);
    }

    [Fact]
    public async Task At_most_eight_frames_wait_for_a_slow_stream()
    {
        const int frames = 100;
        int handed = 0, taken = 0, most = 0;
        var stream = new KeptStream
        {
            Writing = () =>
            {
                // Without a limit every frame is handed over during the first write.
                if (taken == 0)
                {
                    SpinWait.SpinUntil(() => Volatile.Read(ref handed) == frames, TimeSpan.FromMilliseconds(200));
                }

                taken++;
                most = Math.Max(most, Volatile.Read(ref handed) - taken);
            },
        };
        var writer = new FrameWriter(stream);

        await Task.Run(() =>
        {
            for (int i = 0; i < frames; i++)
            {
                writer.Write([1]);
                Interlocked.Increment(ref handed);
            }
        }).WaitAsync(Patience);
        writer.Finish();

        Assert.Equal(frames, taken);
        Assert.InRange(most, 1, 8);
    }

    [Fact]
    public async Task The_writer_says_how_long_the_game_waited_for_room()
    {
        using var taken = new ManualResetEventSlim();
        using var room = new ManualResetEventSlim();
        var stream = new KeptStream { Gate = room, Reached = taken };

        // The writer reads the time only once it has to wait, so that is when the stream goes on.
        var writer = new FrameWriter(stream, new WaitClock(room));
        await Task.Run(() =>
        {
            writer.Write([1]);
            taken.Wait();
            for (int i = 0; i < FrameWriter.MostWaiting; i++)
            {
                writer.Write([1]);
            }

            Assert.Equal(TimeSpan.Zero, writer.TakeWaited());
            writer.Write([1]);
        }).WaitAsync(Patience);

        Assert.Equal(TimeSpan.FromSeconds(3), writer.TakeWaited());
        Assert.Equal(TimeSpan.Zero, writer.TakeWaited());
        writer.Finish();
    }

    [Fact]
    public void A_recording_stopped_before_its_first_picture_is_ready_says_so()
    {
        var recording = new VideoRecording(null, "clip.mp4", 60, null);
        using var log = new StringWriter();
        recording.Follow(new FrameCapture());

        recording.Finish(log);

        Assert.Equal($"The recording stopped before its first picture was ready, so clip.mp4 wasn't saved.{Environment.NewLine}", log.ToString());
    }

    [Fact]
    public void A_recording_stopped_before_any_frame_says_nothing()
    {
        var recording = new VideoRecording(null, "clip.mp4", 60, null);
        using var log = new StringWriter();

        recording.Finish(log);

        Assert.Empty(log.ToString());
    }

    [Theory]
    [InlineData(144, 60)]
    [InlineData(300, 60)]
    [InlineData(60, 60)]
    [InlineData(59.94, 60)]
    [InlineData(45, 60)]
    [InlineData(144, 24)]
    public void A_video_keeps_its_own_rate_however_fast_the_game_draws(double drawn, int video)
    {
        const int seconds = 20;
        var pace = new VideoPace(video);

        // From a time other than zero, as recordings start in the middle of play.
        int pictures = Enumerable.Range(0, (int)(drawn * seconds)).Sum(i => pace.Due(100 + (i / drawn)));

        Assert.InRange(pictures, (video * seconds) - 2, (video * seconds) + 2);
    }

    [Fact]
    public void A_game_drawing_at_the_videos_rate_has_every_frame_in_it_once()
    {
        // Frames that come up to 40 percent of a frame early or late.
        var random = new Random(7);
        var pace = new VideoPace(60);
        pace.Due(0);

        for (int i = 1; i < 1000; i++)
        {
            Assert.Equal(1, pace.Due((i + (random.NextDouble() * 0.8) - 0.4) / 60));
        }
    }

    [Fact]
    public void A_frame_after_a_stall_is_shown_for_as_long_as_it_took()
    {
        var pace = new VideoPace(60);
        pace.Due(0);

        Assert.Equal(15, pace.Due(0.25));
        Assert.Equal(1, pace.Due(0.25 + (1 / 60.0)));
    }

    private static Task WriteMoreThanFit(FrameWriter writer) => Task.Run(() =>
    {
        for (int i = 0; i < FrameWriter.MostWaiting * 4; i++)
        {
            writer.Write([1]);
        }
    }).WaitAsync(Patience);

    /// <summary>Moves on by three seconds each time it is read, and opens the gate.</summary>
    private sealed class WaitClock(ManualResetEventSlim gate) : TimeProvider
    {
        private long _seconds;

        public override long TimestampFrequency => 1;

        public override long GetTimestamp()
        {
            gate.Set();
            return _seconds += 3;
        }
    }

    private sealed class KeptStream : MemoryStream
    {
        public ManualResetEventSlim? Reached { get; init; }

        public ManualResetEventSlim? Gate { get; init; }

        public Exception? Failure { get; init; }

        public Action? Writing { get; init; }

        public bool Closed { get; private set; }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            Reached?.Set();
            Gate?.Wait();
            Writing?.Invoke();
            if (Failure is not null)
            {
                throw Failure;
            }

            // The array overload: a derived MemoryStream's span overload calls back into it.
            base.Write(buffer.ToArray(), 0, buffer.Length);
        }

        protected override void Dispose(bool disposing)
        {
            Closed = true;
            base.Dispose(disposing);
        }
    }
}

/// <summary>Runs ffmpeg for real, which takes a moment.</summary>
[Trait("Speed", "Slow")]
public sealed class LiveVideoTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("super-live-video-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void A_live_video_holds_a_picture_for_every_frame_until_the_window_changes_size()
    {
        string video = Path.Combine(_folder, "clip.mp4");
        string shot = Path.Combine(_folder, "shot.png");
        using var capture = new GameCapture();
        capture.StartRecording(video, 30);

        // The first frame isn't drawn, so the second gets its picture.
        FrameCapture first = new(), second = new(), resized = new();
        capture.Follow(first);
        capture.Follow(first);

        // A screenshot shares its frame's picture with the video.
        capture.Screenshot(shot);
        capture.Follow(second);
        first.Complete(new byte[16 * 16 * 4], 16, 16);
        second.Complete(new byte[16 * 16 * 4], 16, 16);
        capture.Accept(second.Pixels, 16, 16, toVideo: false);
        capture.AcceptRead();
        Assert.True(capture.IsRecording);

        capture.Follow(resized);
        resized.Complete(new byte[32 * 16 * 4], 32, 16);
        capture.AcceptRead();

        Assert.False(capture.IsRecording);
        Assert.True(File.Exists(shot));
        Assert.Equal(3, FramesIn(video));
    }

    [Fact]
    public void A_live_video_holds_its_last_picture_while_nothing_is_drawn()
    {
        string video = Path.Combine(_folder, "clip.mp4");
        using var capture = new GameCapture();
        capture.StartRecording(video, 30);

        // Nothing to hold yet, so this time isn't in the video.
        capture.FollowLive(3, null);
        Assert.Equal(1, capture.PicturesDue(5));
        var picture = new FrameCapture();
        capture.Follow(picture);
        picture.Complete(new byte[16 * 16 * 4], 16, 16);
        capture.AcceptRead();

        capture.FollowLive(5.5, null);
        capture.FollowLive(6, null);
        capture.StopRecording();

        Assert.Equal(31, FramesIn(video));
    }

    private static int FramesIn(string video)
    {
        // framecrc writes a line for each frame, after its # lines.
        using var ffmpeg = Process.Start(new ProcessStartInfo("ffmpeg", ["-loglevel", "error", "-i", video, "-f", "framecrc", "-"])
        {
            RedirectStandardOutput = true,
            UseShellExecute = false,
        })!;
        string report = ffmpeg.StandardOutput.ReadToEnd();
        ffmpeg.WaitForExit();
        return report.Split('\n', StringSplitOptions.RemoveEmptyEntries).Count(line => !line.StartsWith('#'));
    }
}
