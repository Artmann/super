using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Super.Materials;

/// <summary>
/// One octave of a <see cref="PerlinNode"/>: a wrapping lattice of <paramref name="CellsX"/> by
/// <paramref name="CellsY"/> gradients. <paramref name="GradientX"/> and <paramref name="GradientY"/> hold them a row
/// at a time, or are null when the lattice is too big to store and each is worked out from <paramref name="Seed"/>.
/// </summary>
readonly record struct PerlinOctave(int CellsX, int CellsY, ulong Seed, float Amplitude, float[]? GradientX, float[]? GradientY);

/// <summary>
/// Perlin noise for eight pixels at a time. Each pixel gets the same arithmetic in the same order as
/// <see cref="PerlinNode"/>'s one-pixel path, so both give the same bits and a machine without AVX2 cooks the same image.
/// </summary>
static unsafe class PerlinEight
{
    /// <summary>Whether this machine can run it.</summary>
    public static bool Works => Avx2.IsSupported;

    /// <summary>
    /// The octave at eight places. <paramref name="u"/> and <paramref name="v"/> are from 0 up to 1, one period of the
    /// lattice. The octave must have its gradients stored.
    /// </summary>
    public static Vector256<float> Sample(in PerlinOctave octave, Vector256<float> u, Vector256<float> v)
    {
        var cellsX = Vector256.Create(octave.CellsX);
        var cellsY = Vector256.Create(octave.CellsY);
        var px = u * Vector256.Create((float)octave.CellsX);
        var py = v * Vector256.Create((float)octave.CellsY);
        var fx0 = Vector256.Floor(px);
        var fy0 = Vector256.Floor(py);

        // Rounding can carry a value just under 1 up to a whole period.
        var x0 = Wrapped(Vector256.ConvertToInt32(fx0), cellsX);
        var y0 = Wrapped(Vector256.ConvertToInt32(fy0), cellsY);
        var x1 = Wrapped(x0 + Vector256<int>.One, cellsX);
        var y1 = Wrapped(y0 + Vector256<int>.One, cellsY);
        var fx = px - fx0;
        var fy = py - fy0;
        var near = y0 * cellsX;
        var far = y1 * cellsX;
        var one = Vector256<float>.One;

        fixed (float* gradientX = octave.GradientX, gradientY = octave.GradientY)
        {
            var n00 = Corner(gradientX, gradientY, near + x0, fx, fy);
            var n10 = Corner(gradientX, gradientY, near + x1, fx - one, fy);
            var n01 = Corner(gradientX, gradientY, far + x0, fx, fy - one);
            var n11 = Corner(gradientX, gradientY, far + x1, fx - one, fy - one);

            var sx = Fade(fx);
            var sy = Fade(fy);
            var top = n00 + sx * (n10 - n00);
            var bottom = n01 + sx * (n11 - n01);

            return top + sy * (bottom - top);
        }
    }

    /// <summary>Each value held to 0..1 by <see cref="Math.Clamp(float, float, float)"/>'s rules: only one under 0 or over 1 is replaced.</summary>
    public static Vector256<float> Clamped(Vector256<float> value)
    {
        value = Vector256.ConditionalSelect(Vector256.LessThan(value, Vector256<float>.Zero), Vector256<float>.Zero, value);

        return Vector256.ConditionalSelect(Vector256.GreaterThan(value, Vector256<float>.One), Vector256<float>.One, value);
    }

    // The places are from 0 to a whole period, so only a whole period itself needs wrapping.
    static Vector256<int> Wrapped(Vector256<int> at, Vector256<int> cells)
    {
        return Vector256.ConditionalSelect(Vector256.Equals(at, cells), Vector256<int>.Zero, at);
    }

    static Vector256<float> Corner(float* gradientX, float* gradientY, Vector256<int> at, Vector256<float> dx, Vector256<float> dy)
    {
        return Avx2.GatherVector256(gradientX, at, 4) * dx + Avx2.GatherVector256(gradientY, at, 4) * dy;
    }

    static Vector256<float> Fade(Vector256<float> t)
    {
        return t * t * t * (t * (t * Vector256.Create(6f) - Vector256.Create(15f)) + Vector256.Create(10f));
    }
}
