using System.Numerics;

namespace Rendition.Passes;

/// <summary>A part of the screen in normalised device coordinates, -1 to 1 across and down.</summary>
internal readonly record struct ScreenRect(float MinX, float MinY, float MaxX, float MaxY)
{
    public static readonly ScreenRect Empty = new(float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);
    public static readonly ScreenRect Full = new(-1f, -1f, 1f, 1f);

    public bool IsEmpty => MinX > MaxX || MinY > MaxY;

    public ScreenRect Union(ScreenRect other) => new(
        MathF.Min(MinX, other.MinX), MathF.Min(MinY, other.MinY), MathF.Max(MaxX, other.MaxX), MathF.Max(MaxY, other.MaxY));

    public bool Overlaps(ScreenRect other) =>
        MinX <= other.MaxX && other.MinX <= MaxX
        && MinY <= other.MaxY && other.MinY <= MaxY;

    /// <summary>Where a box in the world lands on screen, or all of it when the box reaches behind the camera.</summary>
    public static ScreenRect OfBox(Vector3 min, Vector3 max, in Matrix4x4 viewProjection)
    {
        var rect = Empty;
        for (int corner = 0; corner < 8; corner++)
        {
            var point = new Vector3(
                (corner & 1) != 0 ? max.X : min.X,
                (corner & 2) != 0 ? max.Y : min.Y,
                (corner & 4) != 0 ? max.Z : min.Z);
            var clip = Vector4.Transform(new Vector4(point, 1f), viewProjection);
            if (clip.W <= 1e-5f)
            {
                return Full;
            }

            float x = clip.X / clip.W;
            float y = clip.Y / clip.W;
            rect = rect.Union(new ScreenRect(x, y, x, y));
        }

        return rect;
    }
}

/// <summary>A piece of glass to draw: which draw it is, how far away its middle is along the view, and where it lands on screen.</summary>
internal readonly record struct GlassItem(int Draw, float Depth, ScreenRect Rect, bool CanRefract);

internal enum TransparentStepKind
{
    /// <summary>Particles <see cref="TransparentStep.First"/> to First + Count of the sorted list.</summary>
    Particles,

    /// <summary>Copies the picture so far, for glass after it to see through.</summary>
    Copy,

    /// <summary>The draw at <see cref="TransparentStep.First"/>, bending what's behind it when <see cref="TransparentStep.Refracts"/>.</summary>
    Glass,

    /// <summary>The simulated pool at <see cref="TransparentStep.First"/> of the frame's pool draws, its particles sorted on the GPU.</summary>
    Pool,
}

internal readonly record struct TransparentStep(TransparentStepKind Kind, int First, int Count = 0, bool Refracts = false);

/// <summary>
/// Puts glass and particles in one order, furthest first, so each blends over what's
/// behind it. Glass sees the scene through a copy of the picture, so the copy is made
/// again before a pane that something drawn since the last copy overlaps. A frame makes
/// at most <see cref="MaxCopies"/>; glass after that blends without bending. Particles drawn
/// <see cref="Particle.OverGlass"/> come after all the glass.
/// </summary>
internal static class TransparentPlan
{
    /// <summary>
    /// The middle and radius of a draw in the world, from its part's bounds. A draw without
    /// any is taken as its origin, and as covering the whole screen. A draw that sways in <paramref name="wind"/> grows
    /// by as far as it can sway.
    /// </summary>
    internal static (Vector3 Center, float Radius) Bounds(in DrawItem draw, List<PartDetail> details, WindReach wind = default)
    {
        ref readonly var transform = ref draw.Transform;
        if (draw.Detail.Index == 0)
        {
            return (transform.Translation, float.PositiveInfinity);
        }

        var detail = details[draw.Detail.Index];
        float scale = MathF.Sqrt(MathF.Max(
            new Vector3(transform.M11, transform.M12, transform.M13).LengthSquared(),
            MathF.Max(
                new Vector3(transform.M21, transform.M22, transform.M23).LengthSquared(),
                new Vector3(transform.M31, transform.M32, transform.M33).LengthSquared())));
        return (Vector3.Transform(detail.Center, transform),
            (detail.Radius + MathF.Abs(draw.Swim.Amplitude)) * scale + wind.Pad(draw.Material));
    }

    public const int MaxCopies = 4;

    /// <summary>
    /// Writes the steps into <paramref name="steps"/>. <paramref name="glass"/> is sorted in
    /// place, furthest first. <paramref name="particles"/> must already be furthest first. Each of
    /// <paramref name="pools"/> is placed by the depth of its middle, or after all the glass when it is drawn
    /// <see cref="PoolDraw.OverGlass"/>.
    /// </summary>
    public static void Build(
        Span<GlassItem> glass, ReadOnlySpan<Particle> particles, ReadOnlySpan<PoolDraw> pools, in TransparentView view, List<TransparentStep> steps)
    {
        steps.Clear();
        glass.Sort(FurthestFirst);
        Span<PoolItem> order = pools.Length <= 64 ? stackalloc PoolItem[pools.Length] : new PoolItem[pools.Length];
        int under = SortPools(pools, view, order);

        var walk = new Walk(particles, view, steps);
        int nextGlass = 0;
        int nextPool = 0;
        while (nextGlass < glass.Length || nextPool < under)
        {
            if (nextPool < under && (nextGlass == glass.Length || order[nextPool].Depth > glass[nextGlass].Depth))
            {
                walk.ParticlesBehind(order[nextPool].Depth);
                walk.Pool(order[nextPool++].Index);
            }
            else
            {
                walk.ParticlesBehind(glass[nextGlass].Depth);
                walk.Glass(glass[nextGlass++]);
            }
        }

        walk.ParticlesBehind(float.NegativeInfinity, all: true);
        foreach (var pool in order[under..])
        {
            walk.Pool(pool.Index);
        }
    }

    // Sorts the pools into order, those under glass furthest first and then those over glass as they came, and says
    // how many are under glass.
    private static int SortPools(ReadOnlySpan<PoolDraw> pools, in TransparentView view, Span<PoolItem> order)
    {
        int under = 0;
        for (int i = 0; i < pools.Length; i++)
        {
            under += pools[i].OverGlass ? 0 : 1;
        }

        int nextUnder = 0;
        int nextOver = under;
        for (int i = 0; i < pools.Length; i++)
        {
            float depth = Depth(pools[i].Center, view.Eye, view.Forward);
            order[pools[i].OverGlass ? nextOver++ : nextUnder++] = new PoolItem(i, depth);
        }

        order[..under].Sort(static (a, b) => b.Depth != a.Depth ? b.Depth.CompareTo(a.Depth) : a.Index.CompareTo(b.Index));
        return under;
    }

    // A pool to place, and how far its middle is.
    private readonly record struct PoolItem(int Index, float Depth);

    // The steps written so far: the particles drawn, the copies made, and what has been drawn since the last copy.
    private ref struct Walk(ReadOnlySpan<Particle> particles, in TransparentView view, List<TransparentStep> steps)
    {
        private readonly ReadOnlySpan<Particle> _particles = particles;
        private readonly TransparentView _view = view;
        private int _drawn;
        private int _copies;
        private ScreenRect _sinceCopy = ScreenRect.Empty;

        // Draws the particles not yet drawn that are further than depth, or all of them.
        public void ParticlesBehind(float depth, bool all = false)
        {
            int first = _drawn;
            while (_drawn < _particles.Length && (all || Depth(_particles[_drawn], _view.Eye, _view.Forward) > depth))
            {
                _drawn++;
            }

            if (_drawn > first)
            {
                steps.Add(new TransparentStep(TransparentStepKind.Particles, first, _drawn - first));
                _sinceCopy = _sinceCopy.Union(Bounds(_particles[first.._drawn], _view.ViewProjection));
            }
        }

        // A pool's particles could be anywhere, so they count as covering the whole screen.
        public void Pool(int index)
        {
            steps.Add(new TransparentStep(TransparentStepKind.Pool, index));
            _sinceCopy = ScreenRect.Full;
        }

        public void Glass(in GlassItem item)
        {
            bool refracts = Refracts(item);
            steps.Add(new TransparentStep(TransparentStepKind.Glass, item.Draw, Refracts: refracts));
            _sinceCopy = _sinceCopy.Union(item.Rect);
        }

        // Whether a pane bends what's behind it, adding a copy of the picture before it when one is due and the frame
        // has copies left: the first pane that can bend, and any whose part of the screen something drawn since overlaps.
        private bool Refracts(in GlassItem item)
        {
            if (!item.CanRefract)
            {
                return false;
            }

            if (_copies == 0 || (_sinceCopy.Overlaps(item.Rect) && _copies < MaxCopies))
            {
                steps.Add(new TransparentStep(TransparentStepKind.Copy, 0));
                _copies++;
                _sinceCopy = ScreenRect.Empty;
                return true;
            }

            // The copy is still right here, unless something drawn since covers this pane.
            return !_sinceCopy.Overlaps(item.Rect);
        }
    }

    /// <summary>How far a point is from the eye along the view, as particles are sorted.</summary>
    public static float Depth(Vector3 point, Vector3 eye, Vector3 forward) => Vector3.Dot(point - eye, forward);

    // Over-glass particles come last in the sorted list and count as nearer than any glass.
    private static float Depth(in Particle particle, Vector3 eye, Vector3 forward) =>
        ParticleOrder.IsOverGlass(particle) ? float.NegativeInfinity : Depth(particle.Position, eye, forward);

    private static ScreenRect Bounds(ReadOnlySpan<Particle> particles, in Matrix4x4 viewProjection)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (ref readonly var particle in particles)
        {
            var reach = new Vector3(particle.Size);
            min = Vector3.Min(min, particle.Position - reach);
            max = Vector3.Max(max, particle.Position + reach);
        }

        return ScreenRect.OfBox(min, max, viewProjection);
    }

    private static int FurthestFirst(GlassItem a, GlassItem b)
    {
        int compared = b.Depth.CompareTo(a.Depth);
        return compared != 0 ? compared : a.Draw.CompareTo(b.Draw);
    }
}
