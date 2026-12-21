using Rendition;

namespace Super.Tests;

public class LiveRecordingTests
{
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
    public void A_picture_left_to_the_next_frame_is_kept_once()
    {
        var pending = new PendingPictures();
        var picture = new FrameCapture();
        pending.Add(picture);
        pending.Add(picture);
        picture.Complete(new byte[4], 1, 1);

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
    public void The_game_does_not_wait_for_a_stream_that_is_busy()
    {
        using var gate = new ManualResetEventSlim();
        var stream = new KeptStream { Gate = gate };
        var writer = new FrameWriter(stream);

        // Would never return if it wrote on this thread, as nothing has opened the gate yet.
        writer.Write([1]);
        writer.Write([2]);
        gate.Set();
        writer.Finish();

        Assert.Equal([1, 2], stream.ToArray());
    }

    [Fact]
    public void Frames_after_the_stream_breaks_are_dropped_without_waiting()
    {
        var stream = new KeptStream { Broken = true };
        var writer = new FrameWriter(stream);
        for (int i = 0; i < FrameWriter.MostWaiting * 4; i++)
        {
            writer.Write([1]);
        }

        writer.Finish();

        Assert.Empty(stream.ToArray());
        Assert.True(stream.Closed);
    }

    private sealed class KeptStream : MemoryStream
    {
        public ManualResetEventSlim? Gate { get; init; }

        public bool Broken { get; init; }

        public bool Closed { get; private set; }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            Gate?.Wait();
            if (Broken)
            {
                throw new IOException("The pipe has been ended.");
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
