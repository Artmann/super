using System.Numerics;

namespace Super;

/// <summary>
/// Where the speakers stand, in the order their samples go: front left, front right, centre, subwoofer, back left, back
/// right, side left, side right, as far as each is there. It pans sounds between them, and folds a mix down to stereo.
/// </summary>
internal sealed class SpeakerLayout
{
    /// <summary>The most channels any layout has.</summary>
    public const int MostChannels = 8;

    // The subwoofer has no direction. Nothing is panned to it.
    private const float NoAngle = float.NaN;
    private const float Half = 0.70710677f;

    // A sound this much of its distance off to the side or more is panned to a point. One more overhead or underfoot
    // than that, over 60 degrees, spreads to every speaker.
    private const float PointFrom = 0.5f;

    private readonly float[] _angles;

    // The speakers round the listener, clockwise from the back left.
    private readonly int[] _ring;
    private readonly int[] _pairs;
    private readonly float[] _foldLeft;
    private readonly float[] _foldRight;

    private SpeakerLayout(uint mask, bool binaural, params float[] degrees)
    {
        Mask = mask;
        IsBinaural = binaural;
        _angles = [.. degrees.Select(angle => angle * MathF.PI / 180)];
        _ring = [.. Enumerable.Range(0, degrees.Length).Where(speaker => !float.IsNaN(degrees[speaker])).OrderBy(speaker => degrees[speaker])];

        // Every speaker on the left has its other half one channel on.
        _pairs = [.. Enumerable.Range(0, degrees.Length).Where(speaker => degrees[speaker] < 0)];

        // The fronts whole, and the rest 3 dB down: the centre to both sides, the others to their own.
        _foldLeft = [.. degrees.Select((angle, speaker) => speaker == 0 ? 1 : speaker == 1 || !(angle <= 0) ? 0 : Half)];
        _foldRight = [.. degrees.Select((angle, speaker) => speaker == 1 ? 1 : speaker == 0 || !(angle >= 0) ? 0 : Half)];
    }

    public static SpeakerLayout Stereo { get; } = new(0x3, false, -30, 30);

    public static SpeakerLayout Headphones { get; } = new(0x3, true, -30, 30);

    public static SpeakerLayout Quad { get; } = new(0x33, false, -45, 45, -135, 135);

    public static SpeakerLayout Surround51 { get; } = new(0x3F, false, -30, 30, 0, NoAngle, -110, 110);

    public static SpeakerLayout Surround71 { get; } = new(0x63F, false, -30, 30, 0, NoAngle, -150, 150, -90, 90);

    public int Channels => _angles.Length;

    /// <summary>The left channel of each left and right pair, the front first. The right one comes after it.</summary>
    public ReadOnlySpan<int> Pairs => _pairs;

    /// <summary>True when the two channels go one to each ear, so placed sounds go through a <see cref="HeadFilter"/>.</summary>
    public bool IsBinaural { get; }

    /// <summary>Which speakers there are, as a WAV file says it.</summary>
    public uint Mask { get; }

    /// <summary>The layout for a choice of speakers, with <paramref name="own"/> for <see cref="Speakers.Auto"/>.</summary>
    public static SpeakerLayout For(Speakers speakers, SpeakerLayout own) => speakers switch
    {
        Speakers.Stereo => Stereo,
        Speakers.Headphones => Headphones,
        Speakers.Quad => Quad,
        Speakers.Surround51 => Surround51,
        Speakers.Surround71 => Surround71,
        _ => own,
    };

    /// <summary>
    /// Each speaker's gain for a sound at <paramref name="direction"/> from the listener, in the listener's own frame: x
    /// to the right, y up and z behind. The two speakers it's between share it, by vector-based amplitude panning, and the
    /// total power is always 1.
    /// </summary>
    public void Pan(Vector3 direction, Span<float> gains)
    {
        gains.Clear();
        float across = MathF.Sqrt(direction.X * direction.X + direction.Z * direction.Z);
        float distance = direction.Length();
        float point = distance > 1e-6f ? MathF.Min(1, across / distance / PointFrom) : 0;
        if (point > 0)
        {
            PanAround(MathF.Atan2(direction.X, -direction.Z), gains);
        }

        if (point < 1)
        {
            foreach (int speaker in _ring)
            {
                gains[speaker] = MathF.Sqrt(point * gains[speaker] * gains[speaker] + (1 - point) / _ring.Length);
            }
        }
    }

    /// <summary>Pans to an angle clockwise from straight ahead, from -π to π.</summary>
    private void PanAround(float angle, Span<float> gains)
    {
        // The speaker last passed going clockwise to the sound, which there always is, and the next one.
        int last = 0;
        float into = float.MaxValue;
        for (int i = 0; i < _ring.Length; i++)
        {
            float past = Turn(angle - _angles[_ring[i]]);
            if (past < into)
            {
                into = past;
                last = i;
            }
        }

        int from = _ring[last];
        int to = _ring[(last + 1) % _ring.Length];
        float gap = Turn(_angles[to] - _angles[from]);
        into = MathF.Min(into, gap);
        float first = MathF.Sin(gap - into);
        float second = MathF.Sin(into);
        float scale = 1 / MathF.Sqrt(first * first + second * second);
        gains[from] = first * scale;
        gains[to] = second * scale;
    }

    /// <summary>The same angle from 0 up to a whole turn.</summary>
    private static float Turn(float angle) => angle < 0 ? angle + MathF.Tau : angle;

    /// <summary>
    /// One frame of the mix folded to stereo: the centre goes to both sides and the surrounds to their own, each 3 dB
    /// down. The subwoofer is left out.
    /// </summary>
    public (float Left, float Right) Fold(ReadOnlySpan<float> frame)
    {
        float left = 0;
        float right = 0;
        for (int channel = 0; channel < frame.Length; channel++)
        {
            left += frame[channel] * _foldLeft[channel];
            right += frame[channel] * _foldRight[channel];
        }

        return (left, right);
    }
}
