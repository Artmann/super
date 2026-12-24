namespace Super;

/// <summary>What a fully blocked way does to a sound, and one partly blocked in part.</summary>
/// <param name="Cutoff">Where the low-pass filter cuts off, in hertz.</param>
/// <param name="Decibels">How much quieter it gets, 0 or below.</param>
internal readonly record struct BlockedSound(float Cutoff, float Decibels)
{
    /// <summary>What <see cref="Audio.Occlude"/> uses when the game doesn't say.</summary>
    public const float DefaultCutoff = 800f;
    public const float DefaultDecibels = -9f;

    /// <summary>The volume left of a sound blocked this much, from 0 to 1.</summary>
    public float Gain(float amount) => amount == 0 ? 1 : MathF.Pow(10, Decibels * amount / 20);
}

/// <summary>
/// What a blocked way does to a placed voice: a low-pass filter whose cutoff falls, and a volume drop, as its
/// <see cref="SoundPath"/> gets more blocked. The amount glides to each new answer over <see cref="GlideFrames"/>, a
/// frame at a time, so it never clicks and doesn't depend on the block size. At 0 the sound passes untouched.
/// </summary>
internal struct Muffling
{
    /// <summary>How long the amount takes to reach a new answer: 0.15 s, a little over the gap between two.</summary>
    public const int GlideFrames = MixRate.SampleRate * 15 / 100;

    // The cutoff the filter starts from as the way starts to get blocked, about where hearing ends.
    private const float OpenCutoff = EffectChain.Highest;

    // The filtered sound is mixed in over the first tenth of the amount, so the filter comes and goes without a step.
    private const float FullyFilteredFrom = 0.1f;

    private SoundPath? _path;
    private Ramp _amount;
    private FilterShape _shape;
    private StateFilter _filter;
    private BlockedSound _blocked;
    private float _filtered;
    private float _gain;

    /// <summary>How muffled the voice is now, from 0 to 1.</summary>
    public readonly float Amount => _amount.Value;

    /// <summary>For a new sound: it starts as muffled as its path is blocked.</summary>
    public void ForNewSound(SoundPath? path)
    {
        _path = path;
        _amount.Set(path?.Blocked ?? 0);
        _filter = default;
        _blocked = default;
    }

    /// <summary>Takes the path's latest answer, and what being fully blocked does to a sound.</summary>
    public void StartBlock(BlockedSound blocked)
    {
        float amount = _path?.Blocked ?? 0;
        if (amount != _amount.Target)
        {
            _amount.To(amount, GlideFrames);
        }

        if (blocked != _blocked)
        {
            _blocked = blocked;
            Shape();
        }
    }

    /// <summary>Moves on one frame.</summary>
    public void Step()
    {
        if (_amount.Moving)
        {
            _amount.Step();
            Shape();
        }
    }

    public float Apply(float sample)
    {
        if (_amount.Value == 0)
        {
            return sample;
        }

        float low = _filter.Process(_shape, sample);
        return (sample + (low - sample) * _filtered) * _gain;
    }

    /// <summary>Works out the filter and the gain for the amount.</summary>
    private void Shape()
    {
        float amount = _amount.Value;
        if (amount == 0)
        {
            _filter = default;
            return;
        }

        _shape = FilterShape.LowPass(OpenCutoff * MathF.Pow(_blocked.Cutoff / OpenCutoff, amount));
        _filtered = Math.Min(1, amount / FullyFilteredFrom);
        _gain = _blocked.Gain(amount);
    }
}
