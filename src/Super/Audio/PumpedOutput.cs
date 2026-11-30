namespace Super;

/// <summary>Speakers the game fills from its frames, as in a browser tab, which has no thread to spare for sound.</summary>
internal interface IPumpedSink : IDisposable
{
    /// <summary>
    /// The frames given that haven't played yet, or -1 until the speakers can play: a browser holds sound back until the
    /// player clicks or presses a key.
    /// </summary>
    int Queued { get; }

    /// <summary>Adds a block of interleaved stereo samples after the ones queued.</summary>
    void Queue(ReadOnlySpan<float> stereo);

    /// <summary>Sends what this frame queued on to play.</summary>
    void KeepPlaying();
}

/// <summary>
/// Plays the mix through speakers that the game fills once a frame, with <see cref="Pump"/>, instead of from an audio
/// thread. Each frame tops the speakers up to a lead that covers the time until the next one: at least
/// <see cref="LeastLead"/>, and half again the longest recent frame, up to <see cref="MostLead"/>, so a slow machine
/// plays a little later instead of breaking up. Game thread only.
/// </summary>
internal sealed class PumpedOutput : IMixOutput
{
    /// <summary>The shortest lead, in frames: 100 ms, six frames at 60 a second.</summary>
    public const int LeastLead = MixRate.SampleRate / 10;

    /// <summary>The longest lead, in frames: 300 ms.</summary>
    public const int MostLead = MixRate.SampleRate * 3 / 10;

    // A frame longer than this counts as this long: a stall shouldn't cost a long mix, nor a long lead for long after.
    private const float LongestFrame = 0.25f;

    // How fast a slow frame is forgotten: the longest frame shrinks by this many seconds each second.
    private const float Forgetting = 0.05f;

    private readonly AudioMixing _mixing;
    private readonly IPumpedSink _sink;
    private readonly SinkFill _fill;
    private float _slowest;

    public PumpedOutput(AudioMixing mixing, IPumpedSink sink, TextWriter log)
    {
        _fill = new SinkFill(mixing, new TopUp(this), log);
        _mixing = mixing;
        _sink = sink;
    }

    /// <summary>How far ahead of what plays the speakers are kept now, in frames.</summary>
    public int Lead => Math.Clamp((int)MathF.Ceiling(_slowest * 1.5f * MixRate.SampleRate), LeastLead, MostLead);

    /// <summary>The whole blocks it takes to bring speakers holding <paramref name="queuedFrames"/> frames up to <paramref name="lead"/>.</summary>
    public static int BlocksBehind(int queuedFrames, int lead)
    {
        int missing = Math.Max(0, lead - queuedFrames);
        return (missing + DeviceOutput.BlockFrames - 1) / DeviceOutput.BlockFrames;
    }

    /// <summary>
    /// Fills the speakers after a frame <paramref name="seconds"/> long. Until they play, the frame is mixed and thrown
    /// away instead, as when no device opened, so the sounds keep time with the game.
    /// </summary>
    public void Pump(float seconds)
    {
        seconds = Math.Min(seconds, LongestFrame);
        if (!_fill.Broken && _sink.Queued < 0)
        {
            _mixing.MixFor(seconds, null);
            return;
        }

        _slowest = Math.Max(seconds, _slowest - seconds * Forgetting);
        _fill.Pass();
    }

    // Nothing to stop or start: the device doesn't pump while it's paused, and the game loop mixes instead.
    public void Pause()
    {
    }

    public void Resume()
    {
    }

    public void Dispose() => _sink.Dispose();

    /// <summary>The speakers as a fill sees them: room for the blocks that bring them up to the lead.</summary>
    private sealed class TopUp(PumpedOutput output) : IAudioSink
    {
        public int Free()
        {
            int queued = output._sink.Queued;
            return queued < 0 ? 0 : BlocksBehind(queued, output.Lead);
        }

        public void Queue(ReadOnlySpan<float> stereo) => output._sink.Queue(stereo);

        public void KeepPlaying() => output._sink.KeepPlaying();

        public void Dispose()
        {
        }
    }
}
