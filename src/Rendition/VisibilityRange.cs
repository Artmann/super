using System.Globalization;
using System.Numerics;

namespace Rendition;

/// <summary>
/// How far away one draw is still worth drawing, beyond its <see cref="DrawItem.Fade"/>: how small it may get on screen,
/// how far it casts a shadow, the swap between the parts of a far-off place and the one merged mesh that stands
/// in for them, and the swap between a model's own simpler levels. Every part may be left out. Distances are in metres from the camera to the middle of the draw's
/// bounds, and each change is dithered, like a fade.
/// </summary>
public readonly record struct VisibilityRange
{
    /// <summary>
    /// The fewest pixels across the draw's bounds must cover on screen for it to be drawn, in place of
    /// <see cref="RenderSettings.SmallestPixels"/>: 8 for a pebble nobody misses, say. It dithers away over the last
    /// quarter above that, and its shadow goes with it. Null uses the frame's. A draw marked
    /// <see cref="DrawMarks.AlwaysDrawn"/> is never left out.
    /// </summary>
    public float? SmallestPixels { get; init; }

    /// <summary>
    /// Fades the draw's shadow out with distance from the camera, while the draw itself stays: a small prop's shadow
    /// is gone long before the prop is. Null casts a shadow wherever the draw is drawn.
    /// </summary>
    public DistanceFade? Shadows { get; init; }

    /// <summary>
    /// For a part of a place that has a merged stand-in: fades the part out over these distances, as the stand-in with
    /// the same distances in <see cref="StandsIn"/> fades in. With <see cref="RenderEffects.MergedModels"/> off the part
    /// stays at any distance.
    /// </summary>
    public DistanceFade? GivesWay { get; init; }

    /// <summary>
    /// For a merged stand-in: gone up to the fade's start and whole from its end, keeping the pixels the parts that
    /// <see cref="GivesWay"/> leave in between. With <see cref="RenderEffects.MergedModels"/> off it's never drawn.
    /// </summary>
    public DistanceFade? StandsIn { get; init; }

    /// <summary>
    /// For one level of a model that has simpler versions of its own: gone up to the fade's start and whole from its
    /// end, keeping the pixels the level before it leaves with the same distances in <see cref="LevelOut"/>. With
    /// <see cref="RenderEffects.SimplerModels"/> off it's never drawn.
    /// </summary>
    public DistanceFade? LevelIn { get; init; }

    /// <summary>
    /// For one level of a model that has simpler versions of its own: fades it out over these distances, as the next
    /// level fades in with the same distances in <see cref="LevelIn"/>. It must start no nearer than
    /// <see cref="LevelIn"/> ends. With <see cref="RenderEffects.SimplerModels"/> off it stays at any distance.
    /// </summary>
    public DistanceFade? LevelOut { get; init; }

    /// <summary>
    /// Where the swap is measured from, in the world, in place of the draw's own middle: the middle of the place, given
    /// to every part and to the stand-in alike, so a whole town swaps as one however wide it is. Null measures from the
    /// draw. Only <see cref="GivesWay"/>, <see cref="StandsIn"/>, <see cref="LevelIn"/> and <see cref="LevelOut"/> use it,
    /// and the levels of one model need the same point, since their middles differ.
    /// </summary>
    public Vector3? SwapFrom { get; init; }

    /// <summary>Says why a range can't be used, or returns null when it can.</summary>
    public static string? Problem(VisibilityRange range)
    {
        if (range.SmallestPixels is { } pixels && !(pixels >= 0f && float.IsFinite(pixels)))
        {
            return $"smallest size {pixels.ToString(CultureInfo.InvariantCulture)} must be 0 or more pixels.";
        }

        if (range.SwapFrom is { } place && !(float.IsFinite(place.X) && float.IsFinite(place.Y) && float.IsFinite(place.Z)))
        {
            return "swap point must be a real place, not infinite or NaN.";
        }

        return SwapProblem(range) ?? Problem(range.Shadows, "shadow") ?? Problem(range.GivesWay, "swap")
            ?? Problem(range.StandsIn, "stand-in") ?? Problem(range.LevelIn, "level in") ?? Problem(range.LevelOut, "level out");
    }

    // A range takes one kind of swap, and a level must have faded in before it fades out.
    private static string? SwapProblem(VisibilityRange range)
    {
        if (range is { GivesWay: not null, StandsIn: not null })
        {
            return "range can't both give way to a stand-in and stand in for others.";
        }

        if ((range.GivesWay is not null || range.StandsIn is not null) && (range.LevelIn is not null || range.LevelOut is not null))
        {
            return "range can't both swap with a stand-in and swap levels.";
        }

        if (range is { LevelIn: { } levelIn, LevelOut: { } levelOut } && levelOut.Start < levelIn.End)
        {
            return string.Create(CultureInfo.InvariantCulture,
                $"level fades out from {levelOut.Start}, before it has faded in at {levelIn.End}.");
        }

        return null;
    }

    private static string? Problem(DistanceFade? fade, string name) =>
        fade is { } distances && DistanceFade.Problem(distances) is { } problem ? $"{name} {problem}" : null;
}

/// <summary>
/// How draws' own <see cref="VisibilityRange"/>s count in a frame. The pixel scales are the camera's, as
/// <see cref="Projection.PixelScale"/> gives them, and both are 0 when sizes on screen aren't known or draws aren't
/// left out for being small, which keeps every draw whatever its own smallest size.
/// </summary>
internal readonly record struct RangeRules(float PixelsAtOneUnit, float PixelsPerUnit)
{
    private const float NearestDistance = 0.1f;

    /// <summary>
    /// How far above its smallest size, as a share of it, a draw starts to dither away, so it never pops.
    /// </summary>
    public const float SizeBand = 0.25f;

    /// <summary>Whether own smallest sizes and shadow ranges are ignored, for <see cref="RenderEffects.VisibilityRanges"/> off.</summary>
    public bool Off { get; init; }

    /// <summary>Whether parts stay and stand-ins are left out, for <see cref="RenderEffects.MergedModels"/> off.</summary>
    public bool MergedOff { get; init; }

    /// <summary>Whether the first level stays and the simpler ones are left out, for <see cref="RenderEffects.SimplerModels"/> off.</summary>
    public bool LevelsOff { get; init; }

    /// <summary>
    /// How much of a draw the swap with its stand-in keeps <paramref name="distance"/> from the camera, from 0 to 1. A
    /// stand-in partway in gives its share below 0, so it keeps the other end of the noise from its parts.
    /// </summary>
    public float Swapped(in VisibilityRange range, float distance, bool smooth)
    {
        if (range.StandsIn is { } standsIn)
        {
            return FadedIn(MergedOff ? 0f : 1f - Faded(standsIn, distance, smooth));
        }

        if (range.GivesWay is { } givesWay)
        {
            return MergedOff ? 1f : Faded(givesWay, distance, smooth);
        }

        return Leveled(range, distance, smooth);
    }

    /// <summary>
    /// How much of one level of a model its swaps with the levels either side keep <paramref name="distance"/> from the
    /// camera, from 0 to 1, with a level partway in below 0 like a stand-in. The two swaps never overlap, so at most one
    /// is partway.
    /// </summary>
    private float Leveled(in VisibilityRange range, float distance, bool smooth)
    {
        if (range.LevelIn is { } levelIn)
        {
            float shown = LevelsOff ? 0f : 1f - Faded(levelIn, distance, smooth);
            if (shown < 1f)
            {
                return FadedIn(shown);
            }
        }

        return range.LevelOut is { } levelOut && !LevelsOff ? Faded(levelOut, distance, smooth) : 1f;
    }

    /// <summary>A draw partway in keeps its share from the other end of the noise, so it fills what the one going out leaves.</summary>
    private static float FadedIn(float shown) => shown is > 0f and < 1f ? -shown : shown;

    /// <summary>
    /// How much of a draw its own smallest size keeps, from 0 to 1, with its ball's <paramref name="radius"/> and the
    /// <paramref name="distance"/> from the camera to its middle.
    /// </summary>
    public float Sized(in VisibilityRange range, float radius, float distance, bool smooth)
    {
        float perUnit = PixelsPerUnit + PixelsAtOneUnit / MathF.Max(distance - radius, NearestDistance);
        if (Off || range.SmallestPixels is not { } smallest || !(smallest > 0f) || !(perUnit > 0f) || !float.IsFinite(radius))
        {
            return 1f;
        }

        float above = 2f * radius * perUnit / smallest - 1f;
        if (!smooth)
        {
            return above >= 0f ? 1f : 0f;
        }

        return Math.Clamp(above / SizeBand, 0f, 1f);
    }

    /// <summary>How much of a draw's shadow its shadow range keeps <paramref name="distance"/> from the camera, from 0 to 1.</summary>
    public float Shadowed(in VisibilityRange range, float distance, bool smooth) =>
        range.Shadows is { } shadows && !Off ? Faded(shadows, distance, smooth) : 1f;

    /// <summary>How much a fade keeps at a distance: a straight share, or a cut halfway when fades aren't smooth.</summary>
    public static float Faded(DistanceFade fade, float distance, bool smooth)
    {
        if (!smooth)
        {
            return distance < (fade.Start + fade.End) * 0.5f ? 1f : 0f;
        }

        return fade.Keep(distance);
    }
}

/// <summary>
/// How many of a frame's draws were left out, by why: beyond a fade or a swap with a stand-in, smaller than their own
/// smallest size, and, of those still drawn, how many cast no shadow for being past their shadow range.
/// </summary>
public readonly record struct RangeCounts(int TooFar, int TooSmall, int NoShadow)
{
    /// <summary>How many draws the camera left out for being hidden behind what it saw, with <see cref="RenderEffects.OcclusionCulling"/>.</summary>
    public int Hidden { get; init; }
}

/// <summary>
/// How much of each draw a frame keeps, from 0 to 1, which every view shares: for what the camera and its like see, and
/// for shadows, which a draw's <see cref="VisibilityRange.Shadows"/> can end sooner. A share below 0 keeps that much
/// from the other end of the noise.
/// </summary>
internal sealed class DrawKeeps
{
    private float[] _seen = [];
    private float[] _shadows = [];
    private int _count;
    private int _tooFar;
    private int _tooSmall;
    private int _noShadow;

    /// <summary>How many draws the frame's fades and ranges left out, by why.</summary>
    public RangeCounts Counts => new(_tooFar, _tooSmall, _noShadow);

    /// <summary>Each draw's share in <paramref name="view"/>.</summary>
    public ReadOnlySpan<float> For(in DetailView view) => (view.Shadow ? _shadows : _seen).AsSpan(0, _count);

    /// <summary>Starts a frame of <paramref name="count"/> draws.</summary>
    public void Begin(int count)
    {
        if (_seen.Length < count)
        {
            int room = Math.Max(count, _seen.Length * 2);
            _seen = new float[room];
            _shadows = new float[room];
        }

        _count = count;
        (_tooFar, _tooSmall, _noShadow) = (0, 0, 0);
    }

    /// <summary>
    /// Works out draw <paramref name="index"/>'s shares from where its ball is, and returns whether it casts a shadow
    /// as far as its range goes.
    /// </summary>
    public bool Set(int index, in DrawItem draw, FadeRules? fades, Vector3 center, float radius)
    {
        float far = fades?.Keep(draw, center) ?? 1f;
        float small = 1f;
        float shadow = 1f;
        if (fades is { } rules && draw.Range is { } range)
        {
            float distance = Vector3.Distance(rules.From, center);
            float swap = range.SwapFrom is { } place ? Vector3.Distance(rules.From, place) : distance;
            far *= rules.Ranges.Swapped(range, swap, rules.Smooth);
            small = (draw.Marks & DrawMarks.AlwaysDrawn) != 0 ? 1f : rules.Ranges.Sized(range, radius, distance, rules.Smooth);
            shadow = rules.Ranges.Shadowed(range, distance, rules.Smooth);
        }

        Count(far, small, shadow);
        float seen = far * small * FadeRules.Opacity(fades, draw);
        _seen[index] = seen;
        _shadows[index] = seen * shadow;
        return shadow > 0f;
    }

    private void Count(float far, float small, float shadow)
    {
        if (far == 0f)
        {
            _tooFar++;
        }
        else if (small <= 0f)
        {
            _tooSmall++;
        }
        else if (shadow <= 0f)
        {
            _noShadow++;
        }
    }
}
