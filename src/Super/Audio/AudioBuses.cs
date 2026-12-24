namespace Super;

/// <summary>
/// Game thread: what each channel's effects and sends are, the named reverb buses and the snapshots.
/// It works out what the mix should come to and sends only what changed; the mixer does the gliding.
/// </summary>
internal sealed class AudioBuses(AudioCommands commands, ReverbSlots slots)
{
    /// <summary>How long an effect or a send takes to change when the game doesn't say, in seconds.</summary>
    public const float FadeSeconds = 0.1f;

    /// <summary>How many of the <see cref="MixBuses.MaxReverbs"/> reverbs the game can name; the rest are for places.</summary>
    public const int MaxNamed = 4;

    private static readonly int Channels = Enum.GetValues<Channel>().Length;

    private readonly List<string> _names = [];
    private readonly Dictionary<string, AudioSnapshot> _snapshots = [];
    private readonly ChannelEffects[] _effects = new ChannelEffects[Channels];
    private readonly float[] _sends = new float[Channels * MaxNamed];
    private AudioSnapshot? _snapshot;

    // What the mixer was last told.
    private readonly float[] _sentScales = [.. Enumerable.Repeat(1f, Channels)];
    private readonly ChannelEffects[] _sentEffects = new ChannelEffects[Channels];
    private readonly float[] _sentSends = new float[Channels * MaxNamed];

    public void SetEffects(Channel channel, ChannelEffects effects, float fadeSeconds)
    {
        _effects[(int)channel] = effects;
        Send(fadeSeconds);
    }

    /// <summary>Makes the bus, or gives it other settings.</summary>
    public void SetBus(string bus, Reverb settings)
    {
        int slot = _names.IndexOf(bus);
        if (slot < 0)
        {
            if (_names.Count == MaxNamed)
            {
                throw new InvalidOperationException($"There's no room for the reverb bus '{bus}': there can be {MaxNamed}, and they are {string.Join(", ", _names)}.");
            }

            slot = _names.Count;
            _names.Add(bus);
        }

        slots.Set(slot, settings);
    }

    public void SetSend(Channel channel, string bus, float amount, float fadeSeconds)
    {
        _sends[(int)channel * MaxNamed + SlotOf(bus)] = amount;
        Send(fadeSeconds);
    }

    public void AddSnapshot(string name, AudioSnapshot snapshot)
    {
        foreach ((_, string bus) in snapshot.Sends.Keys)
        {
            SlotOf(bus);
        }

        _snapshots[name] = snapshot;
    }

    public void BlendTo(string? name, float fadeSeconds)
    {
        AudioSnapshot? next = null;
        if (name is not null && !_snapshots.TryGetValue(name, out next))
        {
            throw new ArgumentException($"There's no audio snapshot named '{name}'. Add it with AddSnapshot first. {Known(_snapshots.Keys)}", nameof(name));
        }

        _snapshot = next;
        Send(fadeSeconds);
    }

    private int SlotOf(string bus)
    {
        int slot = _names.IndexOf(bus);
        if (slot < 0)
        {
            throw new ArgumentException($"There's no reverb bus named '{bus}'. Make it with ReverbBus first. {Known(_names)}", nameof(bus));
        }

        return slot;
    }

    private static string Known(IReadOnlyCollection<string> names) =>
        names.Count == 0 ? "There are none yet." : $"There are: {string.Join(", ", names)}.";

    /// <summary>Sends every volume, effect and send that isn't what the mixer was last told.</summary>
    private void Send(float fadeSeconds)
    {
        for (int index = 0; index < Channels; index++)
        {
            var channel = (Channel)index;
            float scale = _snapshot is not null && _snapshot.Volumes.TryGetValue(channel, out float volume) ? volume : 1;
            if (scale != _sentScales[index])
            {
                _sentScales[index] = scale;
                commands.Push(new AudioCommand { Kind = AudioCommandKind.ChannelScale, Channel = channel, Value = scale, FadeSeconds = fadeSeconds });
            }

            ChannelEffects effects = _snapshot is not null && _snapshot.ChannelEffects.TryGetValue(channel, out ChannelEffects set) ? set : _effects[index];
            if (effects != _sentEffects[index])
            {
                _sentEffects[index] = effects;
                commands.Push(new AudioCommand { Kind = AudioCommandKind.ChannelEffects, Channel = channel, Effects = effects, FadeSeconds = fadeSeconds });
            }

            SendToBuses(channel, fadeSeconds);
        }
    }

    private void SendToBuses(Channel channel, float fadeSeconds)
    {
        for (int bus = 0; bus < _names.Count; bus++)
        {
            int send = (int)channel * MaxNamed + bus;
            float amount = _snapshot is not null && _snapshot.Sends.TryGetValue((channel, _names[bus]), out float own) ? own : _sends[send];
            if (amount != _sentSends[send])
            {
                _sentSends[send] = amount;
                slots.Send(channel, bus, amount, fadeSeconds);
            }
        }
    }
}
