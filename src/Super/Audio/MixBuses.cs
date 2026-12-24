namespace Super;

/// <summary>
/// Everything between the voices and the finished mix: each channel's effects, its sends to the reverbs, and the whole
/// mix's own effects. A channel with none of them on is mixed straight into the output, as if this weren't here.
/// Mixing allocates nothing for blocks up to <see cref="AudioMixing.ScratchFrames"/>, which all of the game's are.
/// </summary>
internal sealed class MixBuses
{
    /// <summary>How many reverbs can run at once, the named buses and those round places together.</summary>
    public const int MaxReverbs = 8;

    private readonly ChannelStrip[] _strips = new ChannelStrip[Enum.GetValues<Channel>().Length];
    private readonly ReverbUnit?[] _reverbs = new ReverbUnit?[MaxReverbs];
    private readonly EffectChain _whole = new(2);
    private float[] _voice = new float[AudioMixing.ScratchFrames * 2];
    private float[] _reverbInput = new float[AudioMixing.ScratchFrames * 2];
    private int _frames;

    public MixBuses()
    {
        for (int i = 0; i < _strips.Length; i++)
        {
            _strips[i] = new ChannelStrip();
        }
    }

    /// <summary>The compressor and limiter at the end.</summary>
    public MasterDynamics Dynamics { get; } = new();

    /// <summary>Glides a channel to these effects, or the whole mix for <see cref="Channel.Master"/>.</summary>
    public void SetEffects(Channel channel, in ChannelEffects effects, int frames)
    {
        EffectChain chain = channel == Channel.Master ? _whole : _strips[(int)channel].Effects;
        chain.Set(effects, frames);
    }

    /// <summary>Glides how much of the channel goes to a reverb.</summary>
    public void SetSend(Channel channel, int reverb, float amount, int frames)
    {
        _strips[(int)channel].Sends[reverb].To(amount, frames);
    }

    /// <summary>Puts a reverb in the slot. The game thread makes <paramref name="fresh"/>, so mixing doesn't allocate.</summary>
    public void SetReverb(int slot, Reverb settings, ReverbUnit fresh)
    {
        ReverbUnit reverb = _reverbs[slot] ??= fresh;
        reverb.Set(settings);
    }

    public void StartBlock(int frames)
    {
        _frames = frames;
        if (_voice.Length < frames * 2)
        {
            _voice = new float[frames * 2];
            _reverbInput = new float[frames * 2];
        }

        foreach (ChannelStrip strip in _strips)
        {
            strip.StartBlock(frames);
        }
    }

    /// <summary>Where a voice on the channel mixes to: the output itself, or a cleared buffer to hand to <see cref="Add"/>.</summary>
    public Span<float> Into(Channel channel, Span<float> block)
    {
        if (!_strips[(int)channel].Routed)
        {
            return block;
        }

        Span<float> voice = _voice.AsSpan(0, _frames * 2);
        voice.Clear();
        return voice;
    }

    /// <summary>Adds what a voice mixed into <see cref="Into"/>'s buffer to its channel.</summary>
    /// <param name="reverb">How much of the channel's sends the voice takes.</param>
    public void Add(Channel channel, float reverb)
    {
        ChannelStrip strip = _strips[(int)channel];
        if (strip.Routed)
        {
            strip.Add(_voice.AsSpan(0, _frames * 2), reverb);
        }
    }

    /// <summary>Runs the channels' effects and the reverbs into the block, then the whole mix's effects over it.</summary>
    public void EndBlock(Span<float> block)
    {
        foreach (ChannelStrip strip in _strips)
        {
            if (strip.Routed)
            {
                strip.MixInto(block);
            }
        }

        for (int i = 0; i < MaxReverbs; i++)
        {
            if (_reverbs[i] is { } reverb)
            {
                Span<float> input = _reverbInput.AsSpan(0, _frames * 2);
                input.Clear();
                foreach (ChannelStrip strip in _strips)
                {
                    strip.SendTo(i, input);
                }

                reverb.Process(input, block);
            }
        }

        if (_whole.Active)
        {
            _whole.Process(block);
        }

        Dynamics.Process(block);
    }
}

/// <summary>
/// One channel's part of <see cref="MixBuses"/>. Its buffer has four lanes: the sound's left and right, and the part of
/// them the reverbs hear, which a voice can keep out of. The effects run on all four, so a muffled channel's echoes are
/// muffled too.
/// </summary>
internal sealed class ChannelStrip
{
    private const int Lanes = 4;

    private float[] _buffer = new float[AudioMixing.ScratchFrames * Lanes];
    private int _frames;

    public EffectChain Effects { get; } = new(Lanes);

    /// <summary>How much goes to each reverb.</summary>
    public Ramp[] Sends { get; } = new Ramp[MixBuses.MaxReverbs];

    /// <summary>True when the channel has effects or sends this block, so its voices go through here.</summary>
    public bool Routed { get; private set; }

    public void StartBlock(int frames)
    {
        _frames = frames;
        Routed = Effects.Active || IsSending();
        if (!Routed)
        {
            return;
        }

        if (_buffer.Length < frames * Lanes)
        {
            _buffer = new float[frames * Lanes];
        }

        _buffer.AsSpan(0, frames * Lanes).Clear();
    }

    public void Add(ReadOnlySpan<float> stereo, float reverb)
    {
        for (int frame = 0; frame < _frames; frame++)
        {
            float left = stereo[frame * 2];
            float right = stereo[frame * 2 + 1];
            _buffer[frame * Lanes] += left;
            _buffer[frame * Lanes + 1] += right;
            _buffer[frame * Lanes + 2] += left * reverb;
            _buffer[frame * Lanes + 3] += right * reverb;
        }
    }

    public void MixInto(Span<float> stereo)
    {
        if (Effects.Active)
        {
            Effects.Process(_buffer.AsSpan(0, _frames * Lanes));
        }

        for (int frame = 0; frame < _frames; frame++)
        {
            stereo[frame * 2] += _buffer[frame * Lanes];
            stereo[frame * 2 + 1] += _buffer[frame * Lanes + 1];
        }
    }

    /// <summary>Adds what the channel sends to this reverb, moving its amount on a frame at a time.</summary>
    public void SendTo(int reverb, Span<float> stereo)
    {
        ref Ramp send = ref Sends[reverb];
        if (send.Value == 0 && !send.Moving)
        {
            return;
        }

        for (int frame = 0; frame < _frames; frame++)
        {
            send.Step();
            stereo[frame * 2] += _buffer[frame * Lanes + 2] * send.Value;
            stereo[frame * 2 + 1] += _buffer[frame * Lanes + 3] * send.Value;
        }
    }

    private bool IsSending()
    {
        foreach (ref readonly Ramp send in Sends.AsSpan())
        {
            if (send.Value != 0 || send.Moving)
            {
                return true;
            }
        }

        return false;
    }
}
