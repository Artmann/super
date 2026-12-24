namespace Super;

/// <summary>
/// One running reverb: a feedback delay network. Eight delay lines feed each other through a Hadamard matrix, which
/// loses nothing, so each line's own gain alone sets how fast the echoes fade: 60 dB over <see cref="Reverb.Decay"/>.
/// It works a frame at a time, so the block size makes no difference, and allocates only when made.
/// </summary>
internal sealed class ReverbUnit
{
    private const int Lines = 8;
    private const int LineSize = 8192;
    private const int PreSize = 16384;
    private const int DiffuserSize = 512;

    // Coprime lengths for a size of 1, 30 to 87 ms, so the lines' echoes rarely land together.
    private static readonly int[] LongestLines = [1439, 1783, 2099, 2411, 2819, 3203, 3637, 4177];

    // The lengths of the all-pass filters each side goes through first, which smear a click into many.
    private static readonly int[] DiffuserLengths = [142, 379, 107, 277];
    private const float Diffusion = 0.6f;

    // Below this, -140 dB, for this long, longer than anything stays inside, the reverb has rung out.
    private const float Silent = 1e-7f;
    private const int SilentFrames = 20000;

    private readonly float[] _lines = new float[Lines * LineSize];
    private readonly float[] _pre = new float[PreSize * 2];
    private readonly float[] _diffusers = new float[4 * DiffuserSize];
    private readonly int[] _lengths = new int[Lines];
    private readonly float[] _gains = new float[Lines];
    private readonly float[] _dull = new float[Lines];
    private Reverb? _settings;
    private int _preDelay;
    private float _damping;
    private float _level;
    private int _at;
    private int _quiet = SilentFrames;

    /// <summary>Gives it these settings. Different ones start it from silence, cutting off what still rang.</summary>
    public void Set(Reverb settings)
    {
        if (settings == _settings)
        {
            return;
        }

        _settings = settings;
        Clear();
        _preDelay = (int)(settings.PreDelay * MixRate.SampleRate);
        _damping = settings.Damping * 0.7f;
        float kept = 0;
        for (int i = 0; i < Lines; i++)
        {
            _lengths[i] = (int)(LongestLines[i] * (0.25f + 0.75f * settings.Size));
            _gains[i] = MathF.Pow(10, -3f * _lengths[i] / (settings.Decay * MixRate.SampleRate));
            kept += _gains[i] * _gains[i] / Lines;
        }

        // A network that keeps g² of its energy each time round gives out g² / (1 - g²) of what comes in. This evens
        // that out, so a steady sound's echoes are as loud as itself at a level of 1, however long they ring.
        _level = settings.Level * MathF.Sqrt((1 - kept) / kept);
    }

    /// <summary>
    /// Adds the echoes of <paramref name="input"/>, interleaved stereo, into <paramref name="output"/>. Every pair of
    /// speakers gets its own, unlike the others', at the same power in total however many there are.
    /// </summary>
    public void Process(ReadOnlySpan<float> input, Span<float> output, SpeakerLayout layout)
    {
        ReadOnlySpan<int> pairs = layout.Pairs;
        float level = _level / MathF.Sqrt(pairs.Length);
        Span<float> ends = stackalloc float[Lines];
        for (int i = 0; i * 2 + 1 < input.Length; i++)
        {
            float left = input[i * 2];
            float right = input[i * 2 + 1];
            if (MathF.Abs(left) > Silent || MathF.Abs(right) > Silent)
            {
                _quiet = 0;
            }
            else if (_quiet >= SilentFrames)
            {
                continue;
            }

            Step(left, right, ends);
            for (int pair = 0; pair < pairs.Length; pair++)
            {
                int at = i * layout.Channels + pairs[pair];
                output[at] += Sum(ends, 0, pair) * level;
                output[at + 1] += Sum(ends, 1, pair) * level;
            }
        }

        // One side of a pair's echoes: the even lines or the odd ones, half of them turned over. Which half differs
        // between pairs, so no two sound alike.
        static float Sum(ReadOnlySpan<float> ends, int side, int pair) => pair switch
        {
            0 => ends[side] - ends[side + 2] + ends[side + 4] - ends[side + 6],
            1 => ends[side] + ends[side + 2] - ends[side + 4] - ends[side + 6],
            _ => ends[side] - ends[side + 2] - ends[side + 4] + ends[side + 6],
        };
    }

    /// <summary>Moves on one frame and leaves what came out of each line in <paramref name="ends"/>.</summary>
    private void Step(float left, float right, Span<float> ends)
    {
        int pre = _at & (PreSize - 1);
        _pre[pre * 2] = left;
        _pre[pre * 2 + 1] = right;
        int preRead = (_at - _preDelay) & (PreSize - 1);
        left = Diffuse(1, Diffuse(0, _pre[preRead * 2]));
        right = Diffuse(3, Diffuse(2, _pre[preRead * 2 + 1]));

        Span<float> mixed = stackalloc float[Lines];
        float loudest = 0;
        for (int i = 0; i < Lines; i++)
        {
            float end = _lines[i * LineSize + ((_at - _lengths[i]) & (LineSize - 1))];
            _dull[i] += (end - _dull[i]) * (1 - _damping);
            ends[i] = _dull[i] * _gains[i];
            loudest = MathF.Max(loudest, MathF.Abs(end));
        }

        ends.CopyTo(mixed);
        Mix(mixed);
        for (int i = 0; i < Lines; i++)
        {
            _lines[i * LineSize + (_at & (LineSize - 1))] = mixed[i] + 0.5f * (i % 2 == 0 ? left : right);
        }

        _at++;
        _quiet = loudest > Silent ? 0 : _quiet + 1;
        if (_quiet >= SilentFrames)
        {
            // Rung out: cleared, so what's left never slows it down as denormal numbers, and nothing is mixed.
            Clear();
        }
    }

    /// <summary>An all-pass filter: every pitch keeps its loudness and is spread out in time.</summary>
    private float Diffuse(int filter, float sample)
    {
        Span<float> held = _diffusers.AsSpan(filter * DiffuserSize, DiffuserSize);
        float before = held[(_at - DiffuserLengths[filter]) & (DiffuserSize - 1)];
        float kept = sample + before * Diffusion;
        held[_at & (DiffuserSize - 1)] = kept;
        return before - kept * Diffusion;
    }

    /// <summary>Multiplies by the 8 × 8 Hadamard matrix, scaled to lose and gain nothing.</summary>
    private static void Mix(Span<float> lines)
    {
        for (int half = 1; half < Lines; half *= 2)
        {
            for (int i = 0; i < Lines; i++)
            {
                if ((i & half) == 0)
                {
                    (lines[i], lines[i + half]) = (lines[i] + lines[i + half], lines[i] - lines[i + half]);
                }
            }
        }

        for (int i = 0; i < Lines; i++)
        {
            lines[i] *= 0.35355339f;
        }
    }

    private void Clear()
    {
        Array.Clear(_lines);
        Array.Clear(_pre);
        Array.Clear(_diffusers);
        Array.Clear(_dull);
        _quiet = SilentFrames;
    }
}
