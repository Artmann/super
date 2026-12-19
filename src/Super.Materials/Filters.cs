using System.Numerics;

namespace Super.Materials;

public sealed partial class Gray
{
    /// <summary>
    /// Stretches <paramref name="inLow"/>..<paramref name="inHigh"/> onto <paramref name="outLow"/>..<paramref name="outHigh"/>,
    /// clamping the input first. A <paramref name="gamma"/> over 1 brightens the middle.
    /// </summary>
    public Gray Levels(float inLow = 0f, float inHigh = 1f, float outLow = 0f, float outHigh = 1f, float gamma = 1f)
    {
        if (!(inHigh != inLow))
        {
            throw new ArgumentException($"inHigh must differ from inLow, both are {inLow}.", nameof(inHigh));
        }

        if (!(gamma > 0f))
        {
            throw new ArgumentOutOfRangeException(nameof(gamma), FormattableString.Invariant($"gamma must be above 0, not {gamma}."));
        }

        return new Gray(new LevelsNode(Node, inLow, inHigh, outLow, outHigh, gamma));
    }

    /// <summary>Maps 0 to <paramref name="low"/> and 1 to <paramref name="high"/>. Values outside 0..1 carry on past them.</summary>
    public Gray Remap(float low, float high) => new(new MapNode(Node, v => low + (high - low) * v));

    /// <summary>One minus the value.</summary>
    public Gray Invert() => new(new MapNode(Node, v => 1f - v));

    /// <summary>
    /// Turns a gradient into a mask. A <paramref name="position"/> of 0.3 on an even gradient leaves 30% of it white.
    /// Low <paramref name="contrast"/> softens the edge.
    /// </summary>
    public Gray HistogramScan(float position, float contrast = 0.5f)
    {
        var t = 1f - position;
        var w = MathF.Max(1f - contrast, 0.001f);

        return new Gray(new MapNode(Node, v => Math.Clamp((v - t) / w + 0.5f, 0f, 1f)));
    }

    /// <summary>
    /// Maps each value through straight lines between <paramref name="points"/>, each an input and the output it gives.
    /// The inputs must go up. Below the first input the value is the first output, and above the last it is the last.
    /// There must be at least two points.
    /// </summary>
    public Gray Curve(params (float In, float Out)[] points)
    {
        ArgumentNullException.ThrowIfNull(points);

        if (points.Length < 2)
        {
            throw new ArgumentException($"A curve needs at least two points, not {points.Length}.", nameof(points));
        }

        for (var i = 0; i < points.Length; i++)
        {
            Arguments.Finite(points[i].In, "In");
            Arguments.Finite(points[i].Out, "Out");

            if (i > 0 && !(points[i].In > points[i - 1].In))
            {
                var text = FormattableString.Invariant($"Curve points must go up in In: {points[i].In} comes after {points[i - 1].In}.");

                throw new ArgumentException(text, nameof(points));
            }
        }

        var copy = ((float In, float Out)[])points.Clone();

        return new Gray(new MapNode(Node, v => CurveAt(copy, v)));
    }

    static float CurveAt((float In, float Out)[] points, float v)
    {
        if (v <= points[0].In)
        {
            return points[0].Out;
        }

        for (var i = 1; i < points.Length; i++)
        {
            if (v <= points[i].In)
            {
                var from = points[i - 1];
                var to = points[i];

                return from.Out + (to.Out - from.Out) * ((v - from.In) / (to.In - from.In));
            }
        }

        return points[^1].Out;
    }

    /// <summary>A Gaussian blur whose deviation is <paramref name="radius"/> of the image size. Wraps at the edges.</summary>
    public Gray Blur(float radius)
    {
        Arguments.Between(radius, 0f, 1f, nameof(radius));

        return new Gray(new BlurNode(Node, 1, radius));
    }
}

public sealed partial class Rgb
{
    /// <summary>A Gaussian blur of each channel, whose deviation is <paramref name="radius"/> of the image size. Wraps at the edges.</summary>
    public Rgb Blur(float radius)
    {
        Arguments.Between(radius, 0f, 1f, nameof(radius));

        return new Rgb(new BlurNode(Node, 3, radius));
    }
}

sealed class MapNode(Node input, Func<float, float> map) : Node(1, input)
{
    internal override void Evaluate(EvaluationContext context, float[][] inputs, float[] output)
    {
        context.Rows(y =>
        {
            var start = y * context.Size;

            for (var i = start; i < start + context.Size; i++)
            {
                output[i] = map(inputs[0][i]);
            }
        });
    }
}

sealed class LevelsNode(Node input, float inLow, float inHigh, float outLow, float outHigh, float gamma) : Node(1, input)
{
    internal override void Evaluate(EvaluationContext context, float[][] inputs, float[] output)
    {
        var exponent = 1f / gamma;

        if (gamma == 1f && context.Wide)
        {
            context.Rows(y => Straight(inputs[0].AsSpan(y * context.Size, context.Size), output.AsSpan(y * context.Size, context.Size)));

            return;
        }

        context.Rows(y =>
        {
            var start = y * context.Size;

            for (var i = start; i < start + context.Size; i++)
            {
                var t = Math.Clamp((inputs[0][i] - inLow) / (inHigh - inLow), 0f, 1f);

                output[i] = outLow + (outHigh - outLow) * (gamma == 1f ? t : DMath.Pow(t, exponent));
            }
        });
    }

    /// <summary>A row with no gamma curve, several values at a time. The same arithmetic as one at a time, so the same bits.</summary>
    void Straight(ReadOnlySpan<float> from, Span<float> to)
    {
        var low = new Vector<float>(inLow);
        var range = new Vector<float>(inHigh - inLow);
        var floor = new Vector<float>(outLow);
        var rise = new Vector<float>(outHigh - outLow);
        var i = 0;

        for (; i <= to.Length - Vector<float>.Count; i += Vector<float>.Count)
        {
            var t = (new Vector<float>(from[i..]) - low) / range;

            // Math.Clamp's rules: only a value under 0 or over 1 is replaced.
            t = Vector.ConditionalSelect(Vector.LessThan(t, Vector<float>.Zero), Vector<float>.Zero, t);
            t = Vector.ConditionalSelect(Vector.GreaterThan(t, Vector<float>.One), Vector<float>.One, t);

            (floor + rise * t).CopyTo(to[i..]);
        }

        for (; i < to.Length; i++)
        {
            to[i] = outLow + (outHigh - outLow) * Math.Clamp((from[i] - inLow) / (inHigh - inLow), 0f, 1f);
        }
    }
}
