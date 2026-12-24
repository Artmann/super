namespace Super;

/// <summary>
/// What happens to the sound on its way to the speakers, as <see cref="Audio.Mix"/>: effects on each channel, reverbs,
/// snapshots that blend between whole sets of them, a compressor and limiter at the end, and which speakers it's for.
/// The effects are all off at the start.
/// </summary>
public sealed class AudioMix
{
    private readonly AudioCommands _commands;
    private readonly AudioBuses _buses;
    private readonly AudioMixing _mixing;
    private readonly UserData? _userData;

    internal AudioMix(AudioCommands commands, AudioMixing mixing, UserData? userData)
    {
        _mixing = mixing;
        _userData = userData;
        UseSpeakers(userData?.Get<AudioSpeakers>().Speakers ?? Speakers.Auto);
        var slots = new ReverbSlots(commands);
        _commands = commands;
        _buses = new AudioBuses(commands, slots);
        Places = new ReverbPlaces(slots);
    }

    /// <summary>The reverbs round places, from the <see cref="ReverbZone"/>s.</summary>
    internal ReverbPlaces Places { get; }

    /// <summary>
    /// What the player hears the game through. <see cref="Super.Speakers.Auto"/>, as at the start, follows how the sound
    /// device is set up. It can't tell headphones from speakers, so offer <see cref="Super.Speakers.Headphones"/> in the
    /// settings. Setting it saves it with the player's <see cref="UserData"/>, and it's there again the next time.
    /// </summary>
    public Speakers Speakers
    {
        get => _mixing.Speakers;
        set
        {
            if (!Enum.IsDefined(value))
            {
                throw new ArgumentOutOfRangeException(nameof(Speakers), value, "Speakers must be one of the named choices.");
            }

            UseSpeakers(value);
            if (_userData?.Get<AudioSpeakers>() is { } kept && kept.Speakers != value)
            {
                kept.Speakers = value;
                _userData.Save<AudioSpeakers>();
            }
        }
    }

    /// <summary>
    /// Whether a recording gets a channel for each speaker in <see cref="Speakers"/>. It's off at the start, and a
    /// recording is stereo, with the rest folded in.
    /// </summary>
    public bool RecordsAllSpeakers
    {
        get => _mixing.RecordsAllSpeakers;
        set => _mixing.RecordsAllSpeakers = value;
    }

    /// <summary>
    /// Runs everything on the channel through these effects, gliding to them over <paramref name="fade"/> seconds.
    /// <see cref="Channel.Master"/> is the whole mix, echoes too. <c>default</c> turns them off.
    /// </summary>
    public void Effects(Channel channel, ChannelEffects effects, float fade = AudioBuses.FadeSeconds)
    {
        AudioChecks.CheckChannel(channel, nameof(channel));
        effects.Check(nameof(effects));
        AudioChecks.CheckSeconds(fade, nameof(fade));
        _buses.SetEffects(channel, effects, fade);
    }

    /// <summary>
    /// Makes a reverb that channels can share, under a name for <see cref="Send"/>, or gives one other settings, which
    /// cuts off what still rang in it. There can be four.
    /// </summary>
    public void ReverbBus(string bus, Reverb settings)
    {
        ArgumentException.ThrowIfNullOrEmpty(bus);
        ArgumentNullException.ThrowIfNull(settings);
        settings.Check(nameof(settings));
        _buses.SetBus(bus, settings);
    }

    /// <summary>
    /// Sends this much of the channel, from 0 to 1, to a reverb made with <see cref="ReverbBus"/>. The channel itself
    /// stays as loud as it was, and the echoes come on top. A sound's own <c>reverb</c> scales what it sends.
    /// </summary>
    public void Send(Channel channel, string bus, float amount, float fade = AudioBuses.FadeSeconds)
    {
        AudioChecks.CheckSendChannel(channel, nameof(channel));
        ArgumentException.ThrowIfNullOrEmpty(bus);
        AudioChecks.CheckShare(amount, nameof(amount));
        AudioChecks.CheckSeconds(fade, nameof(fade));
        _buses.SetSend(channel, bus, amount, fade);
    }

    /// <summary>Names a set of volumes, effects and sends for <see cref="Snapshot"/>, replacing one of the same name.</summary>
    public void AddSnapshot(string name, AudioSnapshot snapshot)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentNullException.ThrowIfNull(snapshot);
        _buses.AddSnapshot(name, snapshot);
    }

    /// <summary>
    /// Blends everything the named snapshot sets to its values over <paramref name="fade"/> seconds, and everything the
    /// last one set back to the game's own. Null goes back to the game's own for all of it. The snapshot already on does
    /// nothing, so calling this every tick is fine.
    /// </summary>
    public void Snapshot(string? name, float fade = 0.5f)
    {
        AudioChecks.CheckSeconds(fade, nameof(fade));
        _buses.BlendTo(name, fade);
    }

    /// <summary>Plays for these speakers without keeping the choice, as for one on the command line.</summary>
    internal void UseSpeakers(Speakers speakers) => _mixing.Speakers = Enum.IsDefined(speakers) ? speakers : Speakers.Auto;

    /// <summary>Evens out the whole mix, or stops doing so with null, as at the start.</summary>
    public void Compress(Compressor? compressor)
    {
        compressor?.Check(nameof(compressor));
        _commands.Push(new AudioCommand { Kind = AudioCommandKind.Compressor, Compressor = compressor });
    }

    /// <summary>
    /// Keeps the whole mix under a ceiling, so many sounds at once are turned down together instead of clipping. What's
    /// under it isn't changed. Null takes the limit away, as at the start.
    /// </summary>
    /// <param name="ceiling">The highest it may go, in decibels: 0 is as loud as the speakers take, and -60 the lowest.</param>
    public void Limit(float? ceiling = -0.5f)
    {
        if (ceiling is float decibels && !(decibels >= -60 && decibels <= 0))
        {
            throw new ArgumentOutOfRangeException(nameof(ceiling), decibels, "ceiling must be from -60 to 0 decibels.");
        }

        float highest = ceiling is float at ? MathF.Pow(10, at / 20) : float.PositiveInfinity;
        _commands.Push(new AudioCommand { Kind = AudioCommandKind.Limiter, Value = highest });
    }
}
