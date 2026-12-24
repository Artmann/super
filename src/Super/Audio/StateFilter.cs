namespace Super;

/// <summary>
/// A two-pole low-pass and high-pass filter (a state variable filter with the trapezoidal rule), flat up to its cutoff
/// and falling 12 dB an octave past it. At the cutoff both are 3 dB down. The cutoff may change between any two samples
/// without a click.
/// </summary>
internal struct StateFilter
{
    // 1 / Q. The square root of 2 is a Butterworth filter, with no bump at the cutoff.
    private const float Damping = 1.41421356f;

    // Below this the state is taken as 0, so a filter that rings out in silence doesn't slow down on denormal numbers.
    private const float Silent = 1e-20f;

    private float _a1;
    private float _a2;
    private float _a3;
    private float _band;
    private float _low;

    /// <summary>Sets the cutoff, in hertz, which must be above 0 and below half the sample rate.</summary>
    public void SetCutoff(float hertz)
    {
        float g = MathF.Tan(MathF.PI * hertz / MixRate.SampleRate);
        _a1 = 1 / (1 + g * (g + Damping));
        _a2 = g * _a1;
        _a3 = g * _a2;
    }

    /// <summary>Forgets what it has heard.</summary>
    public void Clear()
    {
        _band = 0;
        _low = 0;
    }

    /// <summary>What's below the cutoff.</summary>
    public float Low(float sample)
    {
        Step(sample, out _, out float low);
        return low;
    }

    private void Step(float sample, out float band, out float low)
    {
        float rest = sample - _low;
        band = _a1 * _band + _a2 * rest;
        low = _low + _a2 * _band + _a3 * rest;
        _band = Settle(2 * band - _band);
        _low = Settle(2 * low - _low);
    }

    private static float Settle(float state) => MathF.Abs(state) < Silent ? 0 : state;
}
