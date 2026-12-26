using System.Numerics;

namespace Super;

/// <summary>
/// How a move gets going and comes to rest. <c>In</c> eases at the start, <c>Out</c> at the
/// end, and <c>InOut</c> at both. The plain <see cref="In"/>, <see cref="Out"/> and
/// <see cref="InOut"/> are cubic. The rest are the usual Penner set, from gentle
/// (<c>Sine</c>) to strong (<c>Expo</c>), and three with character: <c>Back</c> goes a
/// little past and returns, <c>Elastic</c> wobbles like a spring, and <c>Bounce</c> drops
/// like a ball.
/// </summary>
public enum Easing
{
    /// <summary>The same speed all the way, starting and stopping at once.</summary>
    Linear,

    /// <summary>Starts slow and speeds up, ending at full speed. Cubic.</summary>
    In,

    /// <summary>Starts at full speed and slows to a stop. Cubic.</summary>
    Out,

    /// <summary>Starts slow and settles slowly, like a camera on a crane. Cubic.</summary>
    InOut,

    SineIn,
    SineOut,
    SineInOut,
    QuadIn,
    QuadOut,
    QuadInOut,
    QuartIn,
    QuartOut,
    QuartInOut,
    QuintIn,
    QuintOut,
    QuintInOut,
    ExpoIn,
    ExpoOut,
    ExpoInOut,
    CircIn,
    CircOut,
    CircInOut,

    /// <summary>Pulls back a little before it goes.</summary>
    BackIn,

    /// <summary>Goes a little past the end and settles back, like a building popping up.</summary>
    BackOut,

    BackInOut,

    /// <summary>Winds up like a spring before it lets go.</summary>
    ElasticIn,

    /// <summary>Springs past the end and wobbles to rest.</summary>
    ElasticOut,

    ElasticInOut,

    /// <summary>Bounces off the start before it goes.</summary>
    BounceIn,

    /// <summary>Lands and bounces, like a dropped ball.</summary>
    BounceOut,

    BounceInOut,

    /// <summary>
    /// Shoots past the end by about a tenth, swings back a little short and settles, like a damped spring. Gentler
    /// than <see cref="ElasticOut"/>, for a panel or a button popping into place.
    /// </summary>
    Spring,
}

/// <summary>The sums behind <see cref="Easing"/>.</summary>
public static class Ease
{
    // The usual constants for these curves, from Robert Penner's set.
    private const float Back = 1.70158f;
    private const float BackInOutAmount = Back * 1.525f;
    private const float ElasticPeriod = 2f * MathF.PI / 3f;
    private const float ElasticInOutPeriod = 2f * MathF.PI / 4.5f;

    /// <summary>
    /// How far along a move is at this point of its time. The time is from 0 to 1, and
    /// anything outside is held at the ends. The answer starts at 0 and ends at 1, but
    /// <c>Back</c> and <c>Elastic</c> go past those on the way.
    /// </summary>
    public static float Apply(Easing easing, float amount)
    {
        float t = Math.Clamp(amount, 0f, 1f);
        return easing switch
        {
            Easing.Linear => t,
            Easing.BackInOut => BackInOut(t),
            Easing.ElasticInOut => ElasticInOut(t),
            Easing.BounceIn => 1f - Bounce(1f - t),
            Easing.BounceOut => Bounce(t),
            Easing.BounceInOut => BounceInOut(t),
            Easing.Spring => Spring(t),
            _ => FromInCurve(easing, t),
        };
    }

    /// <summary>
    /// A smooth step from 0 to 1 as <paramref name="amount"/> goes from 0 to 1, slow at both ends, and held at the
    /// ends outside. It's the usual <c>t * t * (3 - 2t)</c>.
    /// </summary>
    public static float Smoothstep(float amount)
    {
        float t = Math.Clamp(amount, 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>
    /// A smooth step from 0 at <paramref name="from"/> to 1 at <paramref name="to"/>, as in
    /// <c>Ease.Smoothstep(dusk, night, hour)</c>. With <paramref name="from"/> above <paramref name="to"/> it falls
    /// from the higher edge to the lower.
    /// </summary>
    public static float Smoothstep(float from, float to, float value) =>
        from == to ? (value < from ? 0f : 1f) : Smoothstep((value - from) / (to - from));

    /// <summary>
    /// Moves <paramref name="current"/> towards <paramref name="target"/> by at most <paramref name="maxStep"/>, and
    /// never past it, as in <c>speed = Ease.Towards(speed, wanted, acceleration * time.DeltaSeconds)</c>.
    /// </summary>
    public static float Towards(float current, float target, float maxStep) =>
        MathF.Abs(target - current) <= maxStep ? target : current + MathF.Sign(target - current) * maxStep;

    /// <summary>
    /// Moves a point towards <paramref name="target"/> along the straight line, by at most
    /// <paramref name="maxStep"/>, and never past it.
    /// </summary>
    public static Vector3 Towards(Vector3 current, Vector3 target, float maxStep)
    {
        var gap = target - current;
        float distance = gap.Length();
        return distance <= maxStep || distance == 0f ? target : current + gap / distance * maxStep;
    }

    /// <summary>
    /// The easings that are an In curve, turned around for Out and joined to itself for InOut.
    /// </summary>
    private static float FromInCurve(Easing easing, float t)
    {
        var (family, side) = Split(easing);
        return side switch
        {
            Side.In => In(family, t),
            Side.Out => 1f - In(family, 1f - t),
            _ => t < 0.5f ? In(family, 2f * t) / 2f : 1f - In(family, 2f - 2f * t) / 2f,
        };
    }

    private enum Side
    {
        In,
        Out,
        InOut,
    }

    private static (Easing Family, Side Side) Split(Easing easing) => easing switch
    {
        Easing.In => (Easing.In, Side.In),
        Easing.Out => (Easing.In, Side.Out),
        Easing.InOut => (Easing.In, Side.InOut),
        _ => (Easing.SineIn + ((easing - Easing.SineIn) / 3) * 3, (Side)((easing - Easing.SineIn) % 3)),
    };

    /// <summary>The In curve of a family, named by its In member.</summary>
    private static float In(Easing family, float t) => family switch
    {
        Easing.In => t * t * t,
        Easing.QuadIn => t * t,
        Easing.QuartIn => t * t * t * t,
        Easing.QuintIn => t * t * t * t * t,
        _ => CurvedIn(family, t),
    };

    /// <summary>The In curves that are not a plain power of the time.</summary>
    private static float CurvedIn(Easing family, float t) => family switch
    {
        Easing.SineIn => 1f - MathF.Cos(t * MathF.PI / 2f),
        Easing.ExpoIn => t <= 0f ? 0f : MathF.Pow(2f, 10f * t - 10f),
        Easing.CircIn => 1f - MathF.Sqrt(1f - t * t),
        Easing.BackIn => (Back + 1f) * t * t * t - Back * t * t,
        Easing.ElasticIn => ElasticIn(t),
        _ => throw new ArgumentOutOfRangeException(nameof(family), family, "There is no such easing."),
    };

    private static float ElasticIn(float t)
    {
        if (t <= 0f)
        {
            return 0f;
        }

        if (t >= 1f)
        {
            return 1f;
        }

        return -MathF.Pow(2f, 10f * t - 10f) * MathF.Sin((10f * t - 10.75f) * ElasticPeriod);
    }

    /// <summary>
    /// An underdamped spring let go at 0 and pulled to 1. It dies away by e^-6 by the end, and the end is pinned to
    /// 1 so it lands exactly.
    /// </summary>
    private static float Spring(float t)
    {
        if (t >= 1f)
        {
            return 1f;
        }

        // Dies away this fast, and swings this fast, in radians per unit of time: about a tenth past at the peak.
        const float decay = 6f;
        const float swing = 9f;
        float fade = MathF.Exp(-decay * t);
        return 1f - fade * (MathF.Cos(swing * t) + decay / swing * MathF.Sin(swing * t));
    }

    private static float BounceInOut(float t)
    {
        return t < 0.5f ? (1f - Bounce(1f - 2f * t)) / 2f : (1f + Bounce(2f * t - 1f)) / 2f;
    }

    private static float BackInOut(float t)
    {
        const float c = BackInOutAmount;
        if (t < 0.5f)
        {
            float u = 2f * t;
            return u * u * ((c + 1f) * u - c) / 2f;
        }

        float v = 2f * t - 2f;
        return (v * v * ((c + 1f) * v + c) + 2f) / 2f;
    }

    private static float ElasticInOut(float t)
    {
        if (t <= 0f || t >= 1f)
        {
            return t;
        }

        float wave = MathF.Sin((20f * t - 11.125f) * ElasticInOutPeriod);
        return t < 0.5f
            ? -(MathF.Pow(2f, 20f * t - 10f) * wave) / 2f
            : MathF.Pow(2f, -20f * t + 10f) * wave / 2f + 1f;
    }

    /// <summary>A ball dropped from 1 bouncing to rest at 0, read upside down: Bounce Out.</summary>
    private static float Bounce(float t)
    {
        const float strength = 7.5625f;
        const float width = 2.75f;
        if (t < 1f / width)
        {
            return strength * t * t;
        }

        if (t < 2f / width)
        {
            t -= 1.5f / width;
            return strength * t * t + 0.75f;
        }

        if (t < 2.5f / width)
        {
            t -= 2.25f / width;
            return strength * t * t + 0.9375f;
        }

        t -= 2.625f / width;
        return strength * t * t + 0.984375f;
    }
}
