using System.Numerics;

namespace Super.Materials;

/// <summary>How a top goes over a base, and how much of it.</summary>
readonly record struct Blending(BlendMode Mode, float Opacity);

/// <summary>
/// A <see cref="BlendNode"/> worked several values at a time, for the blends whose base, top and mask line up value
/// for value. It does the same arithmetic in the same order as <see cref="BlendNode.Combine"/>, so the result is the
/// same to the last bit.
/// </summary>
static class BlendRows
{
    /// <summary>Whether <paramref name="mode"/> is one this works. Min and max stay on the plain path, whose rules for odd values differ.</summary>
    public static bool Works(BlendMode mode) => mode is not (BlendMode.Min or BlendMode.Max);

    /// <summary>
    /// Blends <paramref name="top"/> over <paramref name="bottom"/> into <paramref name="to"/>, all the same length.
    /// <paramref name="mask"/> is as long, or empty for none.
    /// </summary>
    public static void Blend(Blending blending, ReadOnlySpan<float> bottom, ReadOnlySpan<float> top, ReadOnlySpan<float> mask, Span<float> to)
    {
        var (mode, opacity) = blending;
        var strength = new Vector<float>(opacity);
        var i = 0;

        for (; i <= to.Length - Vector<float>.Count; i += Vector<float>.Count)
        {
            var a = new Vector<float>(bottom[i..]);
            var b = new Vector<float>(top[i..]);
            var amount = mask.IsEmpty ? strength : new Vector<float>(mask[i..]) * strength;

            (a + (Combine(mode, a, b) - a) * amount).CopyTo(to[i..]);
        }

        for (; i < to.Length; i++)
        {
            var a = bottom[i];
            var amount = mask.IsEmpty ? opacity : mask[i] * opacity;

            to[i] = a + (BlendNode.Combine(mode, a, top[i]) - a) * amount;
        }
    }

    /// <summary>
    /// <paramref name="values"/> as they are when there is one for each of <paramref name="room"/>'s places, and
    /// otherwise each repeated into <paramref name="room"/> as many times as it takes to fill it.
    /// </summary>
    public static ReadOnlySpan<float> Spread(ReadOnlySpan<float> values, Span<float> room)
    {
        if (values.Length == room.Length)
        {
            return values;
        }

        var times = room.Length / values.Length;

        for (var i = 0; i < values.Length; i++)
        {
            room.Slice(i * times, times).Fill(values[i]);
        }

        return room;
    }

    static Vector<float> Combine(BlendMode mode, Vector<float> a, Vector<float> b)
    {
        switch (mode)
        {
            case BlendMode.Copy:
                return b;
            case BlendMode.Add:
                return a + b;
            case BlendMode.Subtract:
                return a - b;
            case BlendMode.Multiply:
                return a * b;
            case BlendMode.Screen:
                return Vector<float>.One - (Vector<float>.One - a) * (Vector<float>.One - b);
            case BlendMode.Overlay:
                return Overlay(a, b);
            default:
                throw new InvalidOperationException($"Unknown blend mode {mode}.");
        }
    }

    static Vector<float> Overlay(Vector<float> a, Vector<float> b)
    {
        var one = Vector<float>.One;
        var two = new Vector<float>(2f);
        var dark = two * a * b;
        var light = one - two * (one - a) * (one - b);

        return Vector.ConditionalSelect(Vector.LessThan(a, new Vector<float>(0.5f)), dark, light);
    }
}
