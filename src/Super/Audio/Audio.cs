using System.Numerics;

namespace Super;

/// <summary>
/// Plays sounds and music. Ask for it in a constructor, like <see cref="Content"/>. Calls are cheap and never wait:
/// they're queued and reach the mixer at the end of the frame.
/// </summary>
/// <remarks>
/// The game thread never touches the <see cref="Mixer"/>. It queues <see cref="AudioCommand"/>s, and whatever mixes
/// (the game loop itself in manual mode, the audio thread of a <see cref="DeviceOutput"/> otherwise) takes them through
/// <see cref="AudioDevice.Mixing"/> before each block. Loops and ambiences get ids chosen on the game thread
/// (<see cref="Loops"/> and <see cref="Ambiences"/>), so starting one returns at once; the mixer side maps them to its
/// own. <see cref="Device"/> says who mixes.
/// </remarks>
public sealed class Audio
{
    private readonly Content _content;
    private readonly RandomStream _pitch;
    private readonly float[] _volumes = new float[Enum.GetValues<Channel>().Length];
    private readonly AudioListener _listener;

    /// <param name="content">Where clips and ambiences are named.</param>
    /// <param name="seed">
    /// Seeds everything random in audio: pitch variation here, ambience timing in the mixer. It's never the game's
    /// own <see cref="GameRandom"/>, so audio can't change how a seed plays out.
    /// </param>
    /// <param name="userData">Where the player's choice of speakers is kept. Without it, it lasts until the game closes.</param>
    internal Audio(Content content, int seed, UserData? userData = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        _content = content;
        var random = new GameRandom(seed);
        _pitch = random.Stream("audio pitch");
        var drops = new VoiceDropReport(AudioLoops.MaxIds);
        Device = new AudioDevice(new AudioMixing(random.Stream("audio"), Commands, drops));
        _listener = new AudioListener(Commands);
        Loops = new AudioLoops(content, Commands, new LoopReports(drops, _listener.Paths), random.Stream("audio loop pitch"));
        Ambiences = new AudioAmbiences(content, Commands);
        Mix = new AudioMix(Commands, Device.Mixing, userData);
        Array.Fill(_volumes, 1f);
    }

    /// <summary>Game thread: looping voices, which the game holds an id for.</summary>
    internal AudioLoops Loops { get; }

    /// <summary>Game thread: ambiences, which the game holds an id for.</summary>
    internal AudioAmbiences Ambiences { get; }

    /// <summary>
    /// What happens to the sound on its way to the speakers: effects on each channel, reverbs, snapshots that blend
    /// between whole sets of them, a compressor and limiter at the end, and which speakers it's for.
    /// </summary>
    public AudioMix Mix { get; }

    /// <summary>Game thread: who mixes, and the WAV recording.</summary>
    internal AudioDevice Device { get; }

    /// <summary>The queue to the mixer. Tests read its counts to see what a frame sent.</summary>
    internal AudioCommands Commands { get; } = new();

    /// <summary>
    /// Plays a clip once. Without <paramref name="at"/> it's flat, on <see cref="Channel.Interface"/>, and ignores the
    /// time scale. With it, it's placed in the world on <see cref="Channel.Effects"/>: full volume within
    /// <paramref name="near"/> metres of the camera, silent from <paramref name="far"/>, panned by where it is, and
    /// slowed and paused by <see cref="GameTime.Scale"/>. A placed sound stays where it started, but its pitch still
    /// follows the camera's own movement through the Doppler effect.
    /// </summary>
    /// <param name="pitchVariation">How far the pitch may move up or down, from 0 up to 1. 0.05 is ±5%.</param>
    /// <param name="doppler">How much a placed sound's pitch follows the Doppler effect: 0 not at all, 1 as in air.</param>
    /// <param name="pitch">
    /// The pitch to play at, above 0: 2 is an octave up and runs twice as fast, 0.5 an octave down. Any
    /// <paramref name="pitchVariation"/> varies around it.
    /// </param>
    /// <param name="occlusion">
    /// How much of what stands in the way counts for a placed sound, from 0 (it's never muffled) to 1. See
    /// <see cref="Occlude"/>.
    /// </param>
    /// <param name="reverb">
    /// How much of what its channel sends to the reverbs the sound takes, from 0 (it stays dry) to 1. See
    /// <see cref="AudioMix.Send"/> and <see cref="ReverbZone"/>.
    /// </param>
    public void Play(
        SoundRef clip,
        Vector3? at = null,
        float volume = 1,
        Channel? channel = null,
        float pitchVariation = 0,
        float near = 2,
        float far = 50,
        float doppler = 1,
        float pitch = 1,
        float occlusion = 1,
        float reverb = 1)
    {
        AudioChecks.CheckVolume(volume, nameof(volume));
        AudioChecks.CheckPitch(pitch, nameof(pitch));
        AudioChecks.CheckDoppler(doppler, nameof(doppler));
        AudioChecks.CheckPitchVariation(pitchVariation, nameof(pitchVariation));
        AudioChecks.CheckShare(occlusion, nameof(occlusion));
        AudioChecks.CheckShare(reverb, nameof(reverb));

        AudioChecks.CheckPlace(at, near, far);
        Channel on = channel ?? (at.HasValue ? Channel.Effects : Channel.Interface);
        AudioChecks.CheckChannel(on, nameof(channel));

        var start = new VoiceStart
        {
            Clip = _content.Sounds.ClipOf(clip),
            Channel = on,
            Volume = volume,
            Pitch = pitchVariation > 0 ? pitch * (1 + _pitch.Between(-pitchVariation, pitchVariation)) : pitch,
            Position = at,
            Near = near,
            Far = far,
            FollowsScale = at.HasValue,
            Doppler = doppler,
            Path = _listener.Paths.Track(AudioIdPool.NoId, at, far, occlusion),
            Reverb = reverb,
        };
        if (!Commands.Push(new AudioCommand { Kind = AudioCommandKind.StartVoice, Id = AudioIdPool.NoId, Start = start }))
        {
            start.Path?.Release();
        }
    }

    /// <summary>
    /// Starts a looping sound and gives a handle to stop, move and turn it up and down with, for a loop no entity
    /// holds: an engine that runs while a key is down, or a hum that follows the pointer. It takes what a
    /// <see cref="Sound"/> component takes and makes the same voice: placed when <paramref name="at"/> is given, on
    /// <see cref="Channel.Effects"/>, or flat on <see cref="Channel.Interface"/>; it fades in over 0.1 s and pauses
    /// and slows with <see cref="GameTime.Scale"/>. When every loop id is taken the handle is
    /// <see cref="SoundHandle.IsNone"/> and nothing plays. For a sound that plays once, use <see cref="Play"/>.
    /// </summary>
    public SoundHandle Start(
        SoundRef clip,
        Vector3? at = null,
        float volume = 1,
        Channel? channel = null,
        float pitch = 1,
        float pitchVariation = 0,
        float near = 2,
        float far = 50,
        float doppler = 1,
        float occlusion = 1,
        float reverb = 1)
    {
        int voice = Loops.Start(new SoundLoop
        {
            Clip = clip,
            Volume = volume,
            Channel = channel ?? (at.HasValue ? Channel.Effects : Channel.Interface),
            At = at,
            Near = near,
            Far = far,
            Doppler = doppler,
            Pitch = pitch,
            PitchVariation = pitchVariation,
            Occlusion = occlusion,
            Reverb = reverb,
        });
        return new SoundHandle(voice, doppler);
    }

    /// <summary>Fades a started sound out and lets it go. The handle does nothing from then on.</summary>
    public void Stop(SoundHandle sound, float fadeSeconds = AudioLoops.FadeOutSeconds) => Loops.Stop(sound.Voice, fadeSeconds);

    /// <summary>
    /// Moves a placed sound. Give how fast it moves, in metres a second, for its pitch to follow the Doppler effect
    /// by as much as it was started with. A flat sound stays flat.
    /// </summary>
    public void Move(SoundHandle sound, Vector3 at, Vector3 velocity = default) => Loops.Move(sound.Voice, at, velocity, sound.Doppler);

    /// <summary>Fades a started sound to a new volume.</summary>
    public void Volume(SoundHandle sound, float volume, float fadeSeconds = AudioLoops.FadeInSeconds) =>
        Loops.ChangeVolume(sound.Voice, volume, fadeSeconds);

    /// <summary>
    /// Whether a started sound still plays. False once it's stopped, though it's still fading out, and false when the
    /// voice limit dropped it for louder sounds: stop it and start it again to bring it back.
    /// </summary>
    public bool IsPlaying(SoundHandle sound) => Loops.IsPlaying(sound.Voice);

    /// <summary>
    /// Plays one music track at a time, looping, on <see cref="Channel.Music"/>. A new track cross-fades from the
    /// old one over <paramref name="fadeSeconds"/>. The track already playing does nothing, so calling this every
    /// tick is fine. Null fades the music out.
    /// </summary>
    public void Music(SoundRef? clip, float fadeSeconds = 2)
    {
        Loops.PlayMusic(clip, fadeSeconds);
    }

    /// <summary>Sets a channel's volume, from 0 to 1. Master scales every other channel.</summary>
    public void Volume(Channel channel, float volume)
    {
        AudioChecks.CheckChannel(channel, nameof(channel));
        if (!(volume >= 0 && volume <= 1))
        {
            throw new ArgumentOutOfRangeException(nameof(volume), volume, $"The {channel} volume must be from 0 to 1.");
        }

        _volumes[(int)channel] = volume;
        Commands.Push(new AudioCommand { Kind = AudioCommandKind.ChannelVolume, Channel = channel, Value = volume });
    }

    /// <summary>
    /// Whether the interface makes its theme's <see cref="Ui.UiSounds"/> as the player uses it. It's off until a game
    /// turns it on.
    /// </summary>
    public bool PlaysInterfaceSounds { get; set; }

    /// <summary>The volume last set for the channel. Each starts at 1.</summary>
    public float Volume(Channel channel)
    {
        AudioChecks.CheckChannel(channel, nameof(channel));
        return _volumes[(int)channel];
    }

    /// <summary>
    /// How strong the Doppler effect is for every placed sound, on top of each one's own amount: 1 as in air, 0 off,
    /// and above 1 for a cartoonish swoop. It starts at 1.
    /// </summary>
    public float Doppler
    {
        get;
        set
        {
            AudioChecks.CheckDoppler(value, nameof(Doppler));
            field = value;
            Commands.Push(new AudioCommand { Kind = AudioCommandKind.DopplerScale, Value = value });
        }
    } = 1;

    /// <summary>
    /// Dips <paramref name="target"/> by <paramref name="decibels"/> while any sound plays on <paramref name="by"/>,
    /// going down over <paramref name="attack"/> seconds and coming back over <paramref name="release"/> once the
    /// last one ends. It replaces the rule for that pair, and 0 dB removes it. Music and Ambience start out ducked
    /// under <see cref="Channel.Dialogue"/> by 10 and 6 dB.
    /// </summary>
    /// <param name="decibels">How far down, 0 or below. -6 is about half as loud, -10 about a third.</param>
    public void Duck(Channel target, Channel by, float decibels = -10, float attack = Ducking.AttackSeconds, float release = Ducking.ReleaseSeconds)
    {
        AudioChecks.CheckDuckChannel(target, nameof(target));
        AudioChecks.CheckDuckChannel(by, nameof(by));
        if (target == by)
        {
            throw new ArgumentException($"A channel can't duck under itself, but both target and by are {target}.", nameof(by));
        }

        AudioChecks.CheckDuck(decibels, attack, release);
        Commands.Push(new AudioCommand
        {
            Kind = AudioCommandKind.DuckRule,
            Channel = target,
            By = by,
            Value = decibels,
            FadeSeconds = attack,
            ReleaseSeconds = release,
        });
    }

    /// <summary>
    /// Dips a channel by <paramref name="decibels"/> for a moment, such as under a boss's roar: it goes down over
    /// <paramref name="attack"/> seconds, stays down until <paramref name="seconds"/> have passed since the call, then
    /// comes back over <paramref name="release"/>. Calling it again while one is under way keeps the deeper dip and
    /// the later end.
    /// </summary>
    public void DuckFor(Channel channel, float decibels, float seconds, float attack = Ducking.AttackSeconds, float release = Ducking.ReleaseSeconds)
    {
        AudioChecks.CheckDuckChannel(channel, nameof(channel));
        AudioChecks.CheckDuck(decibels, attack, release);
        AudioChecks.CheckSeconds(seconds, nameof(seconds));
        Commands.Push(new AudioCommand
        {
            Kind = AudioCommandKind.DuckFor,
            Channel = channel,
            Value = decibels,
            HoldSeconds = seconds,
            FadeSeconds = attack,
            ReleaseSeconds = release,
        });
    }

    /// <summary>
    /// Muffles placed sounds by what stands between them and the camera, as <paramref name="by"/> answers. A sound whose
    /// way is fully blocked loses what's above <paramref name="cutoff"/> and gets <paramref name="decibels"/> quieter,
    /// and one partly blocked gets part of both. Changes glide over 0.15 s. Null, as at the start, muffles nothing. Flat
    /// sounds, music and ambiences are never muffled.
    /// </summary>
    /// <param name="cutoff">Where the low-pass filter cuts off a fully blocked sound, from 20 to 20,000 hertz. Lower is duller.</param>
    /// <param name="decibels">How much quieter a fully blocked sound is, 0 or below.</param>
    public void Occlude(IAudioOcclusion? by, float cutoff = BlockedSound.DefaultCutoff, float decibels = BlockedSound.DefaultDecibels)
    {
        AudioChecks.CheckCutoff(cutoff, nameof(cutoff));
        AudioChecks.CheckCut(decibels, nameof(decibels));
        _listener.Paths.By = by;
        Commands.Push(new AudioCommand { Kind = AudioCommandKind.Blocked, Value = cutoff, Decibels = decibels });
    }

    /// <summary>
    /// Ends the frame: sends the camera as the listener, with how fast it moved up to <paramref name="now"/> (the
    /// time on screen, in seconds), and the time scale, then hands over everything queued since the last hand-over.
    /// </summary>
    internal void EndFrame(Camera listener, float scale, double now)
    {
        _listener.EndFrame(listener, scale, now);
        Commands.Publish();
    }

    /// <summary>
    /// Manual mode only: hands over anything still queued, as a frame would, then mixes this many seconds. The
    /// fraction of a frame left over is carried to the next call, so a long run doesn't drift from the clock.
    /// </summary>
    internal void Advance(float seconds)
    {
        if (!Device.Manual)
        {
            throw new InvalidOperationException("The audio can only be advanced by hand when the game drives it, as in tests.");
        }

        AudioChecks.CheckSeconds(seconds, nameof(seconds));
        _listener.Paths.Update();
        Commands.Publish();
        Device.MixFor(seconds);
    }
}
