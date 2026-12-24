using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Super;

/// <summary>
/// How a head and its ears change a sound on its way to each eardrum, from 710 directions round it: the MIT Media Lab's
/// KEMAR dummy-head measurements. Read from <c>kemar.hrir</c> the first time headphones are used.
/// </summary>
/// <remarks>
/// The file holds 368 directions of the right side, for the other side is their mirror image: elevations from -40 to 90
/// degrees in steps of 10, and for each the azimuths from straight ahead round by the right to straight behind. A
/// direction is <see cref="Taps"/> 16-bit samples at 48 kHz for the left ear, then the right, where 16384 is 1. They're
/// scaled so that a sound's power over both ears is 1 on average round the horizon, as a panned sound's is.
/// </remarks>
internal static class HeadModel
{
    public const int Taps = 96;

    private const int LowestElevation = -40;

    // How many azimuths there are in a whole turn at each elevation.
    private static readonly int[] Turns = [56, 60, 72, 72, 72, 72, 72, 60, 56, 45, 36, 24, 12, 1];
    private static readonly int[] FirstOf = FirstOfEach();
    private static readonly Lazy<float[]> Responses = new(Read);

    /// <summary>
    /// The measured direction nearest to this one, in the listener's own frame: x to the right, y up and z behind. A
    /// direction on the left is the right one's complement (<c>~n</c>). At the head itself it's straight ahead.
    /// </summary>
    public static int Nearest(Vector3 direction)
    {
        float across = MathF.Sqrt(direction.X * direction.X + direction.Z * direction.Z);
        float elevation = MathF.Atan2(direction.Y, across) * 180 / MathF.PI;
        int row = Math.Clamp((int)MathF.Round((elevation - LowestElevation) / 10), 0, Turns.Length - 1);
        float azimuth = across > 1e-6f ? MathF.Atan2(MathF.Abs(direction.X), -direction.Z) : 0;
        int column = Math.Min((int)MathF.Round(azimuth / MathF.Tau * Turns[row]), Turns[row] / 2);
        int nearest = FirstOf[row] + column;
        return direction.X < 0 ? ~nearest : nearest;
    }

    /// <summary>What each ear hears of a click from the direction, last sample first.</summary>
    public static (ReadOnlyMemory<float> Left, ReadOnlyMemory<float> Right) Ears(int direction)
    {
        bool mirrored = direction < 0;
        int first = (mirrored ? ~direction : direction) * Taps * 2;
        ReadOnlyMemory<float> left = Responses.Value.AsMemory(first, Taps);
        ReadOnlyMemory<float> right = Responses.Value.AsMemory(first + Taps, Taps);
        return mirrored ? (right, left) : (left, right);
    }

    private static int[] FirstOfEach()
    {
        var first = new int[Turns.Length];
        for (int row = 1; row < Turns.Length; row++)
        {
            first[row] = first[row - 1] + Turns[row - 1] / 2 + 1;
        }

        return first;
    }

    private static float[] Read()
    {
        using Stream file = Assembly.GetExecutingAssembly().GetManifestResourceStream("kemar.hrir")
            ?? throw new InvalidOperationException("kemar.hrir isn't in the assembly.");
        var samples = new short[file.Length / sizeof(short)];
        file.ReadExactly(MemoryMarshal.AsBytes(samples.AsSpan()));
        var responses = new float[samples.Length];
        for (int i = 0; i < samples.Length; i++)
        {
            // Turned round within each ear, so a sample is one dot product with the last ones heard.
            int ear = i / Taps;
            responses[ear * Taps + (Taps - 1 - i % Taps)] = samples[i] / 16384f;
        }

        return responses;
    }
}

/// <summary>
/// Puts one voice somewhere round the listener's head by running it through the <see cref="HeadModel"/>'s response for
/// where it is. When that changes, the block fades from the old response to the new one.
/// </summary>
internal sealed class HeadFilter
{
    private const int Before = HeadModel.Taps - 1;

    // The last samples of the blocks before, then this block's.
    private float[] _heard = new float[Before + AudioMixing.ScratchFrames];
    private int _frames;
    private int _voice = -1;
    private bool _started;
    private int _direction;

    /// <summary>
    /// A cleared mono block for the voice to mix into, before <see cref="Finish"/>. For another voice than last time,
    /// nothing is left of the one before.
    /// </summary>
    public Span<float> Start(int voice, int frames)
    {
        if (voice != _voice)
        {
            _voice = voice;
            _started = false;
            _heard.AsSpan(0, Before).Clear();
        }

        _frames = frames;
        if (_heard.Length < Before + frames)
        {
            Array.Resize(ref _heard, Before + frames);
        }

        Span<float> block = _heard.AsSpan(Before, frames);
        block.Clear();
        return block;
    }

    /// <summary>Adds what each ear hears of the block, from this <see cref="HeadModel.Nearest"/> direction.</summary>
    public void Finish(int direction, Span<float> stereo)
    {
        if (!_started)
        {
            _started = true;
            _direction = direction;
        }

        if (direction == _direction)
        {
            Add(direction, stereo, 1, 0);
        }
        else
        {
            float step = 1f / _frames;
            Add(_direction, stereo, 1 - step, -step);
            Add(direction, stereo, step, step);
            _direction = direction;
        }

        _heard.AsSpan(_frames, Before).CopyTo(_heard);
    }

    /// <summary>Adds the block through one direction's responses, at a gain that moves by <paramref name="slope"/> a frame.</summary>
    private void Add(int direction, Span<float> stereo, float gain, float slope)
    {
        (ReadOnlyMemory<float> left, ReadOnlyMemory<float> right) = HeadModel.Ears(direction);
        ReadOnlySpan<float> leftEar = left.Span;
        ReadOnlySpan<float> rightEar = right.Span;
        for (int frame = 0; frame < _frames; frame++)
        {
            ReadOnlySpan<float> last = _heard.AsSpan(frame, HeadModel.Taps);
            float at = gain + slope * frame;
            stereo[frame * 2] += Dot(last, leftEar) * at;
            stereo[frame * 2 + 1] += Dot(last, rightEar) * at;
        }
    }

    private static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        ReadOnlySpan<Vector4> first = MemoryMarshal.Cast<float, Vector4>(a);
        ReadOnlySpan<Vector4> second = MemoryMarshal.Cast<float, Vector4>(b);
        Vector4 sum = Vector4.Zero;
        for (int i = 0; i < first.Length; i++)
        {
            sum += first[i] * second[i];
        }

        return Vector4.Dot(sum, Vector4.One);
    }
}
