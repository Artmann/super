namespace Super;

/// <summary>
/// What a <see cref="StateFilter"/> does to a sound: cut above or below a pitch, or turn a range up or down. Each is a
/// two-pole filter, and 0 dB passes the sound through bit for bit.
/// </summary>
internal readonly struct FilterShape
{
    // 1 / Q. The square root of 2 is a Butterworth filter, with no bump at the cutoff.
    private const float Damping = 1.41421356f;

    private FilterShape(float g, float k, float direct, float band, float low)
    {
        A1 = 1 / (1 + g * (g + k));
        A2 = g * A1;
        A3 = g * A2;
        Direct = direct;
        Band = band;
        LowPart = low;
    }

    // The filter's own coefficients, then how much of the sound itself and of its two states comes out.
    public readonly float A1;
    public readonly float A2;
    public readonly float A3;
    public readonly float Direct;
    public readonly float Band;
    public readonly float LowPart;

    /// <summary>Flat up to the cutoff, 3 dB down there and falling 12 dB an octave past it.</summary>
    public static FilterShape LowPass(float hertz) => new(Warp(hertz), Damping, 0, 0, 1);

    /// <summary>Flat from the cutoff up, 3 dB down there and falling 12 dB an octave below it.</summary>
    public static FilterShape HighPass(float hertz) => new(Warp(hertz), Damping, 1, -Damping, -1);

    /// <summary>Turns what's well below this pitch up or down, half as many decibels at the pitch itself.</summary>
    public static FilterShape LowShelf(float hertz, float decibels)
    {
        float a = MathF.Pow(10, decibels / 40);
        return new(Warp(hertz) / MathF.Sqrt(a), Damping, 1, Damping * (a - 1), a * a - 1);
    }

    /// <summary>Turns what's well above this pitch up or down, half as many decibels at the pitch itself.</summary>
    public static FilterShape HighShelf(float hertz, float decibels)
    {
        float a = MathF.Pow(10, decibels / 40);
        return new(Warp(hertz) * MathF.Sqrt(a), Damping, a * a, Damping * (1 - a) * a, 1 - a * a);
    }

    /// <summary>Turns about two octaves round this pitch up or down.</summary>
    public static FilterShape Bell(float hertz, float decibels)
    {
        float a = MathF.Pow(10, decibels / 40);
        float k = Damping / a;
        return new(Warp(hertz), k, 1, k * (a * a - 1), 0);
    }

    private static float Warp(float hertz) => MathF.Tan(MathF.PI * hertz / MixRate.SampleRate);
}

/// <summary>
/// A state variable filter with the trapezoidal rule, for one channel of sound. Its <see cref="FilterShape"/> may change
/// between any two samples without a click.
/// </summary>
internal struct StateFilter
{
    // Below this the state is taken as 0, so a filter that rings out in silence doesn't slow down on denormal numbers.
    private const float Silent = 1e-20f;

    private float _band;
    private float _low;

    public float Process(in FilterShape shape, float sample)
    {
        float rest = sample - _low;
        float band = shape.A1 * _band + shape.A2 * rest;
        float low = _low + shape.A2 * _band + shape.A3 * rest;
        _band = Settle(2 * band - _band);
        _low = Settle(2 * low - _low);
        return shape.Direct * sample + shape.Band * band + shape.LowPart * low;
    }

    private static float Settle(float state) => MathF.Abs(state) < Silent ? 0 : state;
}
