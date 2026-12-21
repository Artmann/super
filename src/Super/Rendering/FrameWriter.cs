using System.Collections.Concurrent;

namespace Super;

/// <summary>
/// Writes a video's frames to a stream from a thread of its own, so the game doesn't wait while ffmpeg reads one. When
/// the stream falls <see cref="MostWaiting"/> frames behind, <see cref="Write"/> waits, so no frame is lost and memory
/// stays bounded.
/// </summary>
internal sealed class FrameWriter
{
    /// <summary>How many frames wait at most. One at 1080p takes 8 MB.</summary>
    internal const int MostWaiting = 8;

    private readonly BlockingCollection<byte[]> _frames = new(MostWaiting);
    private readonly Task _writing;
    private readonly TimeProvider _time;
    private Exception? _failure;
    private TimeSpan _waited;

    /// <param name="time">Times the waits; the system's clock by default.</param>
    public FrameWriter(Stream stream, TimeProvider? time = null)
    {
        _time = time ?? TimeProvider.System;
        _writing = Task.Factory.StartNew(() => WriteAll(stream), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    /// <summary>Adds a frame, which must not be changed afterwards.</summary>
    public void Write(byte[] frame)
    {
        if (_frames.TryAdd(frame))
        {
            return;
        }

        long start = _time.GetTimestamp();
        _frames.Add(frame);
        _waited += _time.GetElapsedTime(start);
    }

    /// <summary>How long <see cref="Write"/> has waited for room since this was last called.</summary>
    public TimeSpan TakeWaited()
    {
        var waited = _waited;
        _waited = TimeSpan.Zero;
        return waited;
    }

    /// <summary>
    /// Waits until every frame is written, and closes the stream. Throws what stopped the writing, unless it was ffmpeg
    /// that stopped reading: its exit code says why.
    /// </summary>
    public void Finish()
    {
        _frames.CompleteAdding();
        _writing.GetAwaiter().GetResult();
        _frames.Dispose();
        if (_failure is not null)
        {
            throw new InvalidOperationException($"Couldn't write the video's frames: {_failure.Message}", _failure);
        }
    }

    private void WriteAll(Stream stream)
    {
        bool open = true;
        foreach (byte[] frame in _frames.GetConsumingEnumerable())
        {
            // Once a write has failed, the frames are still taken, so the game never waits for room.
            open = open && Try(() => stream.Write(frame));
        }

        Try(stream.Dispose);
    }

    /// <summary>False when it failed. Nothing is thrown here: it would end the thread, and the game would wait for room forever.</summary>
    private bool Try(Action write)
    {
        try
        {
            write();
            return true;
        }
        catch (Exception exception)
        {
            if (exception is not IOException)
            {
                _failure ??= exception;
            }

            return false;
        }
    }
}
