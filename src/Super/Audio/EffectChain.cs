namespace Super;

/// <summary>
/// A channel's <see cref="ChannelEffects"/> at work on interleaved lanes of sound: the same filters on each. Changes
/// glide, the cutoffs evenly in pitch and the rest in decibels, a frame at a time, so the block size makes no
/// difference. What's off isn't run, so the sound passes it bit for bit.
/// </summary>
internal sealed class EffectChain
{
    /// <summary>The ends of what can be heard, in hertz. A cutoff that's off glides in from there.</summary>
    public const float Lowest = 20;
    public const float Highest = 20000;

    private const int Kinds = 5;
    private const int LowPass = 0;
    private const int HighPass = 1;
    private const int Bass = 2;
    private const int Middle = 3;

    // A cutoff filter comes in over its first third of an octave, so running it or not is never heard as a step.
    private const float FullyInAfter = 1f / 3;

    private static readonly float LowestPitch = MathF.Log2(Lowest);
    private static readonly float HighestPitch = MathF.Log2(Highest);

    private readonly int _mostLanes;

    // One of each per kind. A cutoff's value is its pitch in octaves, and a tone control's its decibels.
    private readonly Ramp[] _values = new Ramp[Kinds];
    private readonly FilterShape[] _shapes = new FilterShape[Kinds];
    private readonly float[] _shares = new float[Kinds];
    private readonly bool[] _on = new bool[Kinds];
    private readonly StateFilter[] _filters;

    public EffectChain(int mostLanes)
    {
        _mostLanes = mostLanes;
        _filters = new StateFilter[mostLanes * Kinds];
        for (int kind = 0; kind < Kinds; kind++)
        {
            _values[kind].Set(Off(kind));
        }
    }

    /// <summary>True when any effect is on, or still on its way in or out.</summary>
    public bool Active
    {
        get
        {
            for (int kind = 0; kind < Kinds; kind++)
            {
                if (_on[kind] || _values[kind].Moving)
                {
                    return true;
                }
            }

            return false;
        }
    }

    public void Set(in ChannelEffects effects, int frames)
    {
        Set(LowPass, effects.LowPass > 0 ? MathF.Log2(effects.LowPass) : HighestPitch, frames);
        Set(HighPass, effects.HighPass > 0 ? MathF.Log2(effects.HighPass) : LowestPitch, frames);
        Set(Bass, effects.Bass, frames);
        Set(Middle, effects.Middle, frames);
        Set(Middle + 1, effects.Treble, frames);
    }

    /// <summary>Runs the effects over whole frames of this many lanes.</summary>
    public void Process(Span<float> samples, int lanes)
    {
        for (int i = 0; i < samples.Length; i += lanes)
        {
            Span<float> frame = samples.Slice(i, lanes);
            for (int kind = 0; kind < Kinds; kind++)
            {
                if (_values[kind].Moving)
                {
                    _values[kind].Step();
                    Shape(kind);
                }

                if (_on[kind])
                {
                    Run(kind, frame);
                }
            }
        }
    }

    private void Run(int kind, Span<float> frame)
    {
        ref readonly FilterShape shape = ref _shapes[kind];
        float share = _shares[kind];
        for (int lane = 0; lane < frame.Length; lane++)
        {
            float sample = frame[lane];
            frame[lane] = sample + (_filters[kind * _mostLanes + lane].Process(shape, sample) - sample) * share;
        }
    }

    private void Set(int kind, float value, int frames)
    {
        if (value == _values[kind].Target)
        {
            return;
        }

        _values[kind].To(value, frames);
        Shape(kind);
    }

    private static float Off(int kind) => kind switch
    {
        LowPass => HighestPitch,
        HighPass => LowestPitch,
        _ => 0,
    };

    /// <summary>Works out a filter for its value, or clears it when that turns it off.</summary>
    private void Shape(int kind)
    {
        float value = _values[kind].Value;
        float past = MathF.Abs(value - Off(kind));
        _on[kind] = past > 0;
        if (past == 0)
        {
            _filters.AsSpan(kind * _mostLanes, _mostLanes).Clear();
            return;
        }

        _shares[kind] = kind <= HighPass ? Math.Min(1, past / FullyInAfter) : 1;
        _shapes[kind] = kind switch
        {
            LowPass => FilterShape.LowPass(MathF.Pow(2, value)),
            HighPass => FilterShape.HighPass(MathF.Pow(2, value)),
            Bass => FilterShape.LowShelf(200, value),
            Middle => FilterShape.Bell(1000, value),
            _ => FilterShape.HighShelf(4000, value),
        };
    }
}
