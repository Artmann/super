namespace Super;

/// <summary>
/// Who mixes: the audio thread of a <see cref="DeviceOutput"/>, the game's frames through a <see cref="PumpedOutput"/>,
/// or the game loop by hand. It also holds the WAV
/// recording, which makes the game loop mix while it runs. Game thread only.
/// </summary>
internal sealed class AudioDevice
{
    private IMixOutput? _output;
    private AudioRecording? _recording;

    // Who mixes. Set with _output, which a state other than None plays through. See "Lifecycle state in engine code"
    // in docs/design/engine.md.
    private DeviceState _state;

    public AudioDevice(AudioMixing mixing)
    {
        Mixing = mixing;
    }

    private enum DeviceState
    {
        /// <summary>No device: the game loop mixes.</summary>
        None,

        /// <summary>The audio thread mixes into the device.</summary>
        Playing,

        /// <summary><see cref="Pause"/> took the mixer back, so the game loop mixes.</summary>
        Paused,

        /// <summary>A recording took the mixer back, and gives it back to the audio thread when it stops.</summary>
        PausedForRecording,

        /// <summary>Both did, so it's given back once the recording has stopped and <see cref="Resume"/> was called.</summary>
        PausedAndRecording,
    }

    /// <summary>Mixer side: only whatever mixes may call it, apart from its clock.</summary>
    public AudioMixing Mixing { get; }

    /// <summary>
    /// True when the game loop drives the mixer, a tick at a time: in tests and headless runs, when no device opened,
    /// and while the device is paused. False while an audio thread plays it through a device.
    /// </summary>
    public bool Manual => _state != DeviceState.Playing;

    /// <summary>
    /// What the mixer is playing, once it has taken the commands handed over so far. Manual mode only, since otherwise
    /// the mixer belongs to another thread.
    /// </summary>
    public IReadOnlyList<PlayingSound> Playing =>
        Manual ? Mixing.Playing() : throw new InvalidOperationException("What's playing can only be read when the game drives the audio, as in tests.");

    /// <summary>
    /// Plays through the default sound device from now on, mixed on an audio thread, and returns true. If the device
    /// won't open, writes one line saying so to <paramref name="log"/>, stays manual and returns false. The audio
    /// thread also writes to <paramref name="log"/> when a sound fails.
    /// </summary>
    /// <param name="openOverride">For tests: a reason it returns fails the open with that reason.</param>
    public bool Open(TextWriter log, Func<string?>? openOverride = null)
    {
        CheckNoOutput();
        if (DeviceOutput.TryOpen(Mixing, log, openOverride) is not { } output)
        {
            return false;
        }

        Play(output);
        return true;
    }

    /// <summary>As <see cref="Open"/>, into other speakers: a stand-in, so tests can run the audio thread.</summary>
    public void UseOutput(IAudioSink sink, TextWriter log)
    {
        CheckNoOutput();
        Play(new DeviceOutput(Mixing, sink, log));
    }

    /// <summary>
    /// Plays through speakers the game fills from its frames, as in a browser: no thread starts, and each frame's
    /// <see cref="Pump"/> fills them.
    /// </summary>
    public void UseOutput(IPumpedSink sink, TextWriter log)
    {
        CheckNoOutput();
        Play(new PumpedOutput(Mixing, sink, log));
    }

    /// <summary>
    /// Once a frame, after a frame <paramref name="seconds"/> long: fills speakers the game feeds itself. Does nothing
    /// for an audio thread's speakers, without speakers, or while paused, when the game loop mixes instead.
    /// </summary>
    public void Pump(float seconds)
    {
        if (_state == DeviceState.Playing && _output is PumpedOutput pumped)
        {
            pumped.Pump(seconds);
        }
    }

    /// <summary>
    /// Takes the mixer back from the audio thread, waiting for it to finish the block it's on. From then until
    /// <see cref="Resume"/> the audio is <see cref="Manual"/>: <see cref="Audio.Advance"/> and
    /// <see cref="AudioMixing.Render(Span{float})"/> mix on the calling thread, and the game loop advances it each tick. Does
    /// nothing without a device or when already paused.
    /// </summary>
    public void Pause() => PauseFor(DeviceState.Paused, DeviceState.PausedForRecording);

    /// <summary>
    /// Ends <see cref="Pause"/> and hands the mixer back to the audio thread, or leaves that to a recording that still
    /// needs it. Does nothing without a device or when it isn't paused.
    /// </summary>
    public void Resume() => EndPauseFor(DeviceState.Paused, DeviceState.PausedForRecording);

    /// <summary>Manual mode only: mixes this many seconds, writing them to the recording if one is running.</summary>
    public void MixFor(float seconds)
    {
        Mixing.MixFor(seconds, _recording);
    }

    /// <summary>
    /// Stops the audio thread and closes the device, if there is one, then ends every sound so streamed clips close
    /// their readers. The game host calls this as it shuts down.
    /// </summary>
    public void Close()
    {
        var recording = _recording;
        _recording = null;
        try
        {
            recording?.Finish();
        }
        finally
        {
            _output?.Dispose();
            _output = null;
            _state = DeviceState.None;
            Mixing.StopAll();
        }
    }

    /// <summary>
    /// Writes everything <see cref="Audio.Advance"/> mixes from now on to a WAV file, until <see cref="StopRecording"/>.
    /// A device is paused for the time, which makes the audio <see cref="Manual"/>: the game loop mixes, a tick at
    /// a time, so the file holds exactly the game's own time.
    /// </summary>
    public void StartRecording(string wavPath)
    {
        if (_recording is not null)
        {
            throw new InvalidOperationException("The audio is already being recorded.");
        }

        StartRecording(new AudioRecording(wavPath, Mixing.ManualLayout, Mixing.RecordsAllSpeakers));
    }

    /// <summary>As above, into a recording that is already open.</summary>
    public void StartRecording(AudioRecording recording)
    {
        if (_recording is not null)
        {
            recording.Dispose();
            throw new InvalidOperationException("The audio is already being recorded.");
        }

        _recording = recording;
        try
        {
            PauseFor(DeviceState.PausedForRecording, DeviceState.Paused);
        }
        catch
        {
            _recording = null;
            recording.Dispose();
            throw;
        }
    }

    /// <summary>Finishes the WAV file and gives the device back to the audio thread, unless it's paused as well. Does nothing when not recording.</summary>
    public void StopRecording()
    {
        var recording = _recording;
        if (recording is null)
        {
            return;
        }

        _recording = null;
        try
        {
            recording.Finish();
        }
        finally
        {
            EndPauseFor(DeviceState.PausedForRecording, DeviceState.Paused);
        }
    }

    private void Play(IMixOutput output)
    {
        _output = output;
        _state = DeviceState.Playing;
    }

    /// <summary>Pauses for one of the two reasons. <paramref name="other"/> is the state it's in when paused for only the other one.</summary>
    private void PauseFor(DeviceState reason, DeviceState other)
    {
        if (_state == DeviceState.Playing)
        {
            _output!.Pause();
            _state = reason;
        }
        else if (_state == other)
        {
            _state = DeviceState.PausedAndRecording;
        }
    }

    /// <summary>Ends one of the two reasons, and plays on when that was the only one.</summary>
    private void EndPauseFor(DeviceState reason, DeviceState other)
    {
        if (_state == DeviceState.PausedAndRecording)
        {
            _state = other;
        }
        else if (_state == reason)
        {
            _state = DeviceState.Playing;
            _output!.Resume();
        }
    }

    private void CheckNoOutput()
    {
        if (_output is not null)
        {
            throw new InvalidOperationException("The audio already plays through a device.");
        }
    }
}
