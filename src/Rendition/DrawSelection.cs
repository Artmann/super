using System.Numerics;
using System.Runtime.Intrinsics;
using Rendition.Passes;

namespace Rendition;

/// <summary>Where a list of draws will be seen from, which decides what can be left out or simplified.</summary>
internal readonly struct DetailView
{
    private const int Places = 8;

    // The six planes side by side, each of x, y, z and distance in a row of its own, so one ball is tried against
    // all of them at once. The last two of the eight places hold planes that see everything.
    private readonly Vector256<float> _xs;
    private readonly Vector256<float> _ys;
    private readonly Vector256<float> _zs;
    private readonly Vector256<float> _distances;
    private readonly bool _cull;

    /// <summary>
    /// Takes the planes from clip space, where what's visible has |x| and |y| and z no larger than w.
    /// With <paramref name="far"/>, z must also be at least 0, for a view with a far plane, such as a
    /// light's into a shadow tile; the camera's reaches forever and has none. Without <paramref name="cull"/>, the view
    /// sees everything, for <see cref="RenderEffects.Culling"/> off.
    /// </summary>
    public DetailView(
        in Matrix4x4 clip, Vector3 eye, float pixelsAtOneUnit, float pixelsPerUnit, float maxError, bool far = false, bool cull = true)
    {
        _cull = cull;
        var x = new Vector4(clip.M11, clip.M21, clip.M31, clip.M41);
        var y = new Vector4(clip.M12, clip.M22, clip.M32, clip.M42);
        var z = new Vector4(clip.M13, clip.M23, clip.M33, clip.M43);
        var w = new Vector4(clip.M14, clip.M24, clip.M34, clip.M44);
        var everything = new Plane(0f, 0f, 0f, 1f);
        ReadOnlySpan<Plane> planes =
        [
            Normalized(w + x), Normalized(w - x), Normalized(w + y), Normalized(w - y), Normalized(w - z),
            far ? Normalized(z) : everything, everything, everything,
        ];
        Span<float> rows = stackalloc float[4 * Places];
        for (int i = 0; i < Places; i++)
        {
            rows[i] = planes[i].Normal.X;
            rows[Places + i] = planes[i].Normal.Y;
            rows[2 * Places + i] = planes[i].Normal.Z;
            rows[3 * Places + i] = planes[i].D;
        }

        _xs = Vector256.Create<float>(rows[..Places]);
        _ys = Vector256.Create<float>(rows.Slice(Places, Places));
        _zs = Vector256.Create<float>(rows.Slice(2 * Places, Places));
        _distances = Vector256.Create<float>(rows.Slice(3 * Places, Places));
        Eye = eye;
        PixelsAtOneUnit = pixelsAtOneUnit;
        PixelsPerUnit = pixelsPerUnit;
        MaxError = maxError;
    }

    public Vector3 Eye { get; }

    /// <summary>Pixels per unit one unit from <see cref="Eye"/>, for a perspective view.</summary>
    public float PixelsAtOneUnit { get; }

    /// <summary>Pixels per unit at any distance, for a parallel view.</summary>
    public float PixelsPerUnit { get; }

    /// <summary>How many pixels a simpler model may stray by. 0 keeps every model at full detail.</summary>
    public float MaxError { get; }

    /// <summary>
    /// The layers this view draws, one bit each: it keeps a draw when either has no layers, or they share one. Zero,
    /// the default, keeps every layer, as shadows, probes and reflections do.
    /// </summary>
    public uint Layers { get; init; }

    /// <summary>
    /// The fewest pixels across a draw's ball may cover on screen before the view leaves it out. Zero, the default,
    /// leaves nothing out for being small.
    /// </summary>
    public float SmallestPixels { get; init; }

    /// <summary>
    /// Whether this view draws shadows, which a draw's <see cref="VisibilityRange.Shadows"/> can end sooner than the
    /// draw itself.
    /// </summary>
    public bool Shadow { get; init; }

    /// <summary>
    /// What this view saw a moment ago, which hides the draws wholly behind it. Null, the default, hides nothing.
    /// </summary>
    public Occluders? Occluders { get; init; }

    /// <summary>Where the view outlines what it leaves out for being hidden, for <see cref="DebugView.Hidden"/>, or null to outline nothing.</summary>
    public HiddenMarks? Marks { get; init; }

    /// <summary>Whether this view keeps a draw on <paramref name="layers"/>.</summary>
    public bool Draws(uint layers) => Layers == 0 || layers == 0 || (Layers & layers) != 0;

    /// <summary>Whether any of a ball, its middle in x, y and z and its radius in w, is in view.</summary>
    public bool CanSee(Vector4 ball) => CanSee(ball, default);

    /// <summary>Also test world boxes against the frustum, for narrow shadow views.</summary>
    public bool TestBoxes { get; init; }

    public bool CanSee(Vector4 ball, Vector3 halfSize)
    {
        if (!_cull)
        {
            return true;
        }

        // How far the ball's middle is in front of each plane. It is out of view when it is more than its radius
        // behind any of them.
        var ahead = _xs * ball.X + _ys * ball.Y + _zs * ball.Z + _distances;
        if (Vector256.LessThanAny(ahead, Vector256.Create(-ball.W)))
        {
            return false;
        }

        // A thin wall can span a light's sphere but lie entirely outside a cube face.
        if (!TestBoxes || halfSize == default)
        {
            return true;
        }

        var reach = Vector256.Abs(_xs) * halfSize.X + Vector256.Abs(_ys) * halfSize.Y + Vector256.Abs(_zs) * halfSize.Z;
        return !Vector256.LessThanAny(ahead, -reach);
    }

    /// <summary>
    /// The view's six planes as x, y and z of the normal and the distance, a point being in view when it is ahead of
    /// all of them, for a compute shader to cull with. A view that culls nothing gives planes that see everything.
    /// </summary>
    public void Planes(Span<Vector4> into)
    {
        for (int i = 0; i < PlaneCount; i++)
        {
            into[i] = _cull ? new Vector4(_xs[i], _ys[i], _zs[i], _distances[i]) : new Vector4(0f, 0f, 0f, 1f);
        }
    }

    /// <summary>How many planes <see cref="Planes"/> gives.</summary>
    public const int PlaneCount = 6;

    private static Plane Normalized(Vector4 plane) => Plane.Normalize(new Plane(plane));
}

/// <summary>
/// How far the frame's wind can move a draw's vertices, in world metres, so a draw's bounds can grow to hold its sway.
/// <paramref name="strength"/> is the wind's, 0 in a calm or with the switch off, and <paramref name="swayOf"/> gives
/// each material's share of the lean.
/// </summary>
internal readonly struct WindReach(float strength, Func<MaterialHandle, float>? swayOf)
{
    public float Strength { get; } = strength;

    /// <summary>
    /// The farthest a vertex of the material can move: the full lean of a vertex 1 m or more up, at a gust's peak,
    /// plus the flutter. Nothing for a material that stands still.
    /// </summary>
    public float Pad(MaterialHandle material)
    {
        if (!(Strength > 0f) || swayOf is null)
        {
            return 0f;
        }

        float sway = swayOf(material);
        return sway > 0f ? Strength * sway + Wind.Flutter : 0f;
    }
}

/// <summary>
/// How draws fade in a frame: by distance from <paramref name="from"/>, the camera, in every view, so a shadow fades
/// with what casts it, with <paramref name="fadeOf"/> giving each material's fade. With <paramref name="smooth"/> off,
/// for <see cref="RenderEffects.Fades"/> off, a fade is a hard cut halfway through it and simpler versions swap at once.
/// </summary>
internal readonly struct FadeRules(Vector3 from, bool smooth, Func<MaterialHandle, DistanceFade?>? fadeOf = null)
{
    public Vector3 From { get; } = from;

    public bool Smooth { get; } = smooth;

    /// <summary>How draws' own <see cref="VisibilityRange"/>s count. The default knows no sizes, so leaves nothing out for one.</summary>
    public RangeRules Ranges { get; init; }

    /// <summary>How much of a draw the fade keeps, from 0 to 1, given where its middle is.</summary>
    public float Keep(in DrawItem draw, Vector3 center)
    {
        var fade = draw.Fade ?? fadeOf?.Invoke(draw.Material);
        if (fade is not { } distances)
        {
            return 1f;
        }

        return RangeRules.Faded(distances, Vector3.Distance(From, center), Smooth);
    }

    /// <summary>
    /// How much of a draw its <see cref="DrawItem.Opacity"/> keeps, from 0 to 1. With <paramref name="rules"/> that
    /// aren't smooth it's all or nothing, and with no rules the opacity still counts.
    /// </summary>
    public static float Opacity(FadeRules? rules, in DrawItem draw)
    {
        if (draw.Opacity is not { } opacity)
        {
            return 1f;
        }

        bool smooth = rules is not { Smooth: false };
        return smooth ? Math.Clamp(opacity, 0f, 1f) : opacity >= 0.5f ? 1f : 0f;
    }
}

/// <summary>
/// How many draws in a view were left out of it: for being smaller on screen than the view's smallest size, and for
/// being hidden behind what the view saw.
/// </summary>
internal readonly record struct ViewLeftOut(int TooSmall, int Hidden)
{
    /// <summary>The counts with one more draw left out, for being too small or else for being hidden.</summary>
    public ViewLeftOut With(bool tooSmall) => tooSmall ? this with { TooSmall = TooSmall + 1 } : this with { Hidden = Hidden + 1 };
}

/// <summary>Picks what a view needs from a list of draws, keeping their order.</summary>
internal static class DrawSelection
{
    private const float NearestDistance = 0.1f;

    /// <summary>
    /// How close to swapping to a finer version, as a share of the error a view allows, a draw starts to dither into
    /// it, drawing both versions with complementary noise so the swap never pops.
    /// </summary>
    public const float CrossFade = 0.25f;

    /// <summary>
    /// Writes the draws to keep into <paramref name="selected"/> and returns how many there are, going by what
    /// <paramref name="measured"/> holds of each, which must be of <paramref name="draws"/>. A draw that sways in the
    /// wind is kept while its sway could still bring it into view. When <paramref name="sources"/> is given, each kept
    /// draw's index in <paramref name="draws"/> is written into it at the same place. Draws fade out with distance,
    /// and a draw near swapping to a finer version is written twice, once for each version, so
    /// <paramref name="selected"/> needs room for twice as many draws.
    /// </summary>
    public static int Select(
        in DetailView view, ReadOnlySpan<DrawItem> draws, DrawBalls measured, Span<DrawItem> selected, Span<int> sources = default) =>
        Select(view, draws, measured, selected, out _, sources);

    /// <summary>
    /// As the other <c>Select</c>, also giving how many draws in view were left out: for covering fewer pixels than the
    /// view's <see cref="DetailView.SmallestPixels"/>, and for being behind its <see cref="DetailView.Occluders"/>.
    /// </summary>
    public static int Select(
        in DetailView view, ReadOnlySpan<DrawItem> draws, DrawBalls measured, Span<DrawItem> selected, out ViewLeftOut left,
        Span<int> sources = default)
    {
        var writer = new SelectionWriter(selected, sources);
        var balls = measured.Balls;
        var halfSizes = measured.HalfSizes;
        var keeps = measured.Keeps.For(view);

        // A draw out of view is left after reading its ball alone, and most draws are out of most views.
        for (int index = 0; index < draws.Length; index++)
        {
            var ball = balls[index];
            float keep = keeps[index];
            if (!view.CanSee(ball, view.TestBoxes ? halfSizes[index] : default) || keep == 0f || !view.Draws(draws[index].Layers))
            {
                continue;
            }

            WriteSeen(ref writer, view, measured, (index, keep), draws[index]);
        }

        left = writer.Left;
        return writer.Count;
    }

    /// <summary>
    /// As the other <c>Select</c>, trying only the draws at the indices <paramref name="among"/>, in their order, for a
    /// view that can't see the rest.
    /// </summary>
    public static int SelectAmong(
        in DetailView view, ReadOnlySpan<int> among, ReadOnlySpan<DrawItem> draws, DrawBalls measured, Span<DrawItem> selected)
    {
        var writer = new SelectionWriter(selected, default);
        var balls = measured.Balls;
        var halfSizes = measured.HalfSizes;
        var keeps = measured.Keeps.For(view);
        foreach (int index in among)
        {
            float keep = keeps[index];
            if (view.CanSee(balls[index], view.TestBoxes ? halfSizes[index] : default) && keep != 0f && view.Draws(draws[index].Layers))
            {
                WriteSeen(ref writer, view, measured, (index, keep), draws[index]);
            }
        }

        return writer.Count;
    }

    /// <summary>
    /// Writes a draw in view, <paramref name="at"/> its index and with the share of it that is kept, unless it is too
    /// small or hidden, which the writer counts.
    /// </summary>
    private static void WriteSeen(
        ref SelectionWriter writer, in DetailView view, DrawBalls measured, (int Index, float Keep) at, in DrawItem draw)
    {
        var (index, keep) = at;
        if (draw.Detail.Index == 0)
        {
            writer.Add(index, draw, Dither(keep), null);
            return;
        }

        float perUnit = PixelsPerUnit(view, measured.Balls[index], measured.Radii[index]);
        if (perUnit < 0f || Hides(view, measured, index, draw))
        {
            writer.Left = writer.Left.With(tooSmall: perUnit < 0f);
            return;
        }

        float pixels = measured.Scales[index] * perUnit;
        var choice = new LevelChoice(measured.PartOf(draw).Levels, pixels, view.MaxError, measured.Smooth && keep > 0f);
        WriteLevels(ref writer, choice, index, draw, keep);
    }

    // A ball is quick to test and a box fits closer, so the box is tried only when the ball isn't hidden. The view's
    // marks then outline a hidden draw.
    private static bool Hides(in DetailView view, DrawBalls measured, int index, in DrawItem draw)
    {
        if (view.Occluders is not { } occluders)
        {
            return false;
        }

        bool hidden = occluders.Hides(measured.Balls[index])
            || (measured.Box(index, draw, out var center, out var half) && occluders.Hides(center, half, draw.Transform));
        if (hidden)
        {
            view.Marks?.Add(measured, index, draw);
        }

        return hidden;
    }

    /// <summary>
    /// The pixels a unit covers at the near side of a draw's ball, or -1 when the ball is fewer than
    /// <see cref="DetailView.SmallestPixels"/> across. A draw always drawn has an endless ball, and is never too small.
    /// </summary>
    private static float PixelsPerUnit(in DetailView view, Vector4 ball, float radius)
    {
        var center = new Vector3(ball.X, ball.Y, ball.Z);
        float distance = MathF.Max(Vector3.Distance(view.Eye, center) - radius, NearestDistance);
        float perUnit = view.PixelsPerUnit + view.PixelsAtOneUnit / distance;
        bool tooSmall = 2f * radius * perUnit < view.SmallestPixels && !float.IsPositiveInfinity(ball.W);
        return tooSmall ? -1f : perUnit;
    }

    /// <summary>
    /// Writes the version of a draw its size on screen calls for. Near the error a view allows, the chosen version is
    /// about to give way to the next finer one, or the full mesh, so both are written: the coarse one keeps a share of
    /// the pixels that shrinks to nothing as the swap comes, and the fine one keeps the rest.
    /// </summary>
    private static void WriteLevels(ref SelectionWriter writer, in LevelChoice choice, int index, in DrawItem draw, float keep)
    {
        int chosen = choice.Chosen();
        DetailLevel? coarseLevel = chosen >= 0 ? choice.Levels[chosen] : null;
        float coarse = coarseLevel is { } level ? choice.CoarseShare(level) : 1f;
        if (coarse < 1f)
        {
            DetailLevel? fineLevel = chosen > 0 ? choice.Levels[chosen - 1] : null;
            writer.Add(index, draw, coarse <= 0f ? Dither(keep) : -(1f - coarse) * keep, fineLevel);
        }

        if (coarse > 0f)
        {
            writer.Add(index, draw, coarse < 1f ? coarse * keep : Dither(keep), coarseLevel);
        }
    }

    /// <summary>A draw's simpler versions, with how many pixels a unit of their error covers and how many a view allows.</summary>
    private readonly record struct LevelChoice(DetailLevel[] Levels, float Pixels, float MaxError, bool Smooth)
    {
        /// <summary>The coarsest version within the error allowed, or -1 for the full mesh.</summary>
        public int Chosen()
        {
            for (int i = Levels.Length - 1; i >= 0; i--)
            {
                if (Levels[i].Error * Pixels <= MaxError)
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>The share of pixels the chosen version keeps in a cross-fade, 1 or more when it's drawn alone.</summary>
        public float CoarseShare(DetailLevel level)
        {
            if (!Smooth)
            {
                return 1f;
            }

            float closeness = level.Error * Pixels / MaxError;
            return MathF.Min((1f - closeness) / CrossFade, 1f);
        }
    }

    /// <summary>Writes kept draws, and where each came from when the caller asked.</summary>
    private ref struct SelectionWriter(Span<DrawItem> selected, Span<int> sources)
    {
        private readonly Span<DrawItem> _selected = selected;
        private readonly Span<int> _sources = sources;

        public int Count { get; private set; }

        /// <summary>How many draws in view weren't written.</summary>
        public ViewLeftOut Left { get; set; }

        /// <summary>Writes one copy of the draw from <paramref name="index"/>, with <paramref name="level"/>'s indices when it has one.</summary>
        public void Add(int index, in DrawItem draw, float dither, DetailLevel? level)
        {
            if (!_sources.IsEmpty)
            {
                _sources[Count] = index;
            }

            ref var item = ref _selected[Count++];
            item = draw;
            item.Dither = dither;
            if (level is { } at)
            {
                item.FirstIndex = at.FirstIndex;
                item.IndexCount = at.IndexCount;
            }
        }
    }

    // A draw kept whole is drawn as usual, with no noise.
    private static float Dither(float keep) => keep >= 1f ? 0f : keep;

    /// <summary>
    /// The world-space ball round one draw, or false when the draw has no bounds, as a draw made
    /// without a part's details doesn't.
    /// </summary>
    public static bool TryBounds(in DrawItem draw, List<PartDetail> details, out Vector3 center, out float radius)
    {
        if (draw.Detail.Index == 0 || draw.Detail.Index >= details.Count)
        {
            center = default;
            radius = 0f;
            return false;
        }

        var detail = details[draw.Detail.Index];
        center = Vector3.Transform(detail.Center, draw.Transform);
        radius = (detail.Radius + MathF.Abs(draw.Swim.Amplitude)) * DrawBalls.Scale(draw.Transform);
        return true;
    }

    /// <summary>How many triangles the draws hold, for the triangle counts in profiles.</summary>
    public static long Triangles(ReadOnlySpan<DrawItem> draws)
    {
        long indices = 0;
        foreach (ref readonly var draw in draws)
        {
            indices += draw.IndexCount;
        }

        return indices / 3;
    }

    /// <summary>
    /// About how many pixels a draw's ball covers in a view: the disc it shows as. A draw with no bounds, or with
    /// the eye inside its ball, may cover any number, so it gives infinity.
    /// </summary>
    public static float PixelsCovered(in DetailView view, in DrawItem draw, List<PartDetail> details)
    {
        if (!TryBounds(draw, details, out var center, out float radius))
        {
            return float.PositiveInfinity;
        }

        float distance = Vector3.Distance(view.Eye, center);
        if (distance <= radius)
        {
            return float.PositiveInfinity;
        }

        float pixels = radius * (view.PixelsPerUnit + view.PixelsAtOneUnit / distance);
        return MathF.PI * pixels * pixels;
    }
}
