namespace Super;

/// <summary>
/// The end of the whole mix: a compressor that evens it out, then a limiter that keeps every sample under a ceiling. Both
/// are off until asked for, and what's below the threshold or the ceiling passes bit for bit. Every speaker always gets
/// the same gain, so nothing moves sideways. It works a frame at a time, so the block size makes no difference.
/// </summary>
internal sealed class MasterDynamics
{
    // How long the limiter takes to come back from silence to full volume after a peak: 0.15 s.
    private const float LimiterRelease = 1f / (MixRate.SampleRate * 0.15f);

    // Closer to 0 dB than this the compressor's gain is taken as 0.
    private const float Settled = 1e-4f;

    private Compressor? _compressor;
    private float _attack;
    private float _release = Glide(0.2f);
    private float _loudness;
    private float _decibels;

    private float _ceiling = float.PositiveInfinity;
    private float _limit = 1;

    public void SetCompressor(Compressor? compressor)
    {
        _compressor = compressor;
        if (compressor is not null)
        {
            _attack = Glide(compressor.Attack);
            _release = Glide(compressor.Release);
        }
    }

    /// <summary>Sets the highest a sample may go, or infinity for no limit.</summary>
    public void SetCeiling(float ceiling) => _ceiling = ceiling;

    public void Process(Span<float> samples, int channels)
    {
        if (_compressor is not null || _decibels != 0)
        {
            Compress(samples, channels);
        }

        if (float.IsFinite(_ceiling) || _limit < 1)
        {
            Limit(samples, channels);
        }
    }

    private void Compress(Span<float> samples, int channels)
    {
        for (int i = 0; i < samples.Length; i += channels)
        {
            Span<float> frame = samples.Slice(i, channels);
            // The loudest sample of late, sinking at the release, so it holds steady through a wave's own swings.
            _loudness = MathF.Max(Peak(frame), _loudness - _loudness * _release);
            float target = Target();
            _decibels += (target - _decibels) * (target < _decibels ? _attack : _release);
            if (MathF.Abs(target - _decibels) < Settled)
            {
                _decibels = target;
            }

            if (_decibels != 0)
            {
                float gain = MathF.Pow(10, _decibels / 20);
                foreach (ref float sample in frame)
                {
                    sample *= gain;
                }
            }
        }
    }

    /// <summary>The gain the compressor is heading for, in decibels.</summary>
    private float Target()
    {
        if (_compressor is not { } compressor)
        {
            return 0;
        }

        float over = _loudness > 0 ? 20 * MathF.Log10(_loudness) - compressor.Threshold : 0;
        return compressor.Gain - (over > 0 ? over * (1 - 1 / compressor.Ratio) : 0);
    }

    /// <summary>
    /// Turns down at once to what the frame needs, with no delay, and comes back in a straight line.
    /// </summary>
    private void Limit(Span<float> samples, int channels)
    {
        for (int i = 0; i < samples.Length; i += channels)
        {
            Span<float> frame = samples.Slice(i, channels);
            float peak = Peak(frame);
            float allowed = peak > _ceiling ? _ceiling / peak : 1;
            _limit = MathF.Min(allowed, MathF.Min(1, _limit + LimiterRelease));
            if (_limit < 1)
            {
                // Clamped too, as rounding could put a peak a hair over.
                foreach (ref float sample in frame)
                {
                    sample = Math.Clamp(sample * _limit, -_ceiling, _ceiling);
                }
            }
        }
    }

    private static float Peak(ReadOnlySpan<float> frame)
    {
        float peak = 0;
        foreach (float sample in frame)
        {
            peak = MathF.Max(peak, MathF.Abs(sample));
        }

        return peak;
    }

    /// <summary>The share of the way to go each frame to get within 1/e over this many seconds.</summary>
    private static float Glide(float seconds) => seconds > 0 ? 1 - MathF.Exp(-1 / (seconds * MixRate.SampleRate)) : 1;
}
