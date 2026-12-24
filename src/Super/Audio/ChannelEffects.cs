namespace Super;

/// <summary>
/// What <see cref="AudioMix.Effects"/> does to everything on a channel. 0 leaves each one off, so <c>default</c> changes
/// nothing.
/// </summary>
/// <param name="LowPass">Cuts what's above this pitch, in hertz from 20 to 20,000: 500 is under water, 2000 through a door.</param>
/// <param name="HighPass">Cuts what's below this pitch, in hertz from 20 to 20,000: 400 is a small radio.</param>
/// <param name="Bass">Turns what's below 200 Hz up or down, in decibels from -24 to 24.</param>
/// <param name="Middle">Turns what's round 1 kHz up or down, in decibels from -24 to 24.</param>
/// <param name="Treble">Turns what's above 4 kHz up or down, in decibels from -24 to 24.</param>
public readonly record struct ChannelEffects(float LowPass = 0, float HighPass = 0, float Bass = 0, float Middle = 0, float Treble = 0)
{
    internal void Check(string name)
    {
        CheckCutoff(LowPass, name, nameof(LowPass));
        CheckCutoff(HighPass, name, nameof(HighPass));
        CheckDecibels(Bass, name, nameof(Bass));
        CheckDecibels(Middle, name, nameof(Middle));
        CheckDecibels(Treble, name, nameof(Treble));
    }

    private static void CheckCutoff(float hertz, string name, string field)
    {
        if (hertz != 0 && !(hertz >= EffectChain.Lowest && hertz <= EffectChain.Highest))
        {
            throw new ArgumentOutOfRangeException(name, hertz, $"{field} must be from 20 to 20000 hertz, or 0 for off.");
        }
    }

    private static void CheckDecibels(float decibels, string name, string field)
    {
        if (!(decibels >= -24 && decibels <= 24))
        {
            throw new ArgumentOutOfRangeException(name, decibels, $"{field} must be from -24 to 24 decibels.");
        }
    }
}

/// <summary>
/// Evens out the whole mix with <see cref="AudioMix.Compress"/>: what's louder than the threshold is turned down, so loud
/// moments and quiet ones come closer together.
/// </summary>
public sealed record Compressor
{
    /// <summary>The level it starts turning down from, in decibels below full scale: -60 to 0.</summary>
    public float Threshold { get; init; } = -18;

    /// <summary>How many decibels over the threshold come out as one: 1 does nothing, 4 is firm. 1 to 100.</summary>
    public float Ratio { get; init; } = 3;

    /// <summary>How fast it turns down, in seconds.</summary>
    public float Attack { get; init; } = 0.01f;

    /// <summary>How fast it comes back, in seconds.</summary>
    public float Release { get; init; } = 0.2f;

    /// <summary>What to turn the result up by, in decibels: 0 to 24.</summary>
    public float Gain { get; init; }

    internal void Check(string name)
    {
        CheckRange(name, nameof(Threshold), Threshold, -60, 0);
        CheckRange(name, nameof(Ratio), Ratio, 1, 100);
        CheckRange(name, nameof(Attack), Attack, 0, 10);
        CheckRange(name, nameof(Release), Release, 0, 10);
        CheckRange(name, nameof(Gain), Gain, 0, 24);
    }

    private static void CheckRange(string name, string field, float value, float least, float most)
    {
        if (!(value >= least && value <= most))
        {
            throw new ArgumentOutOfRangeException(name, value, $"A compressor's {field} must be from {least} to {most}.");
        }
    }
}
