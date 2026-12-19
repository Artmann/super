using System.Numerics;
using System.Runtime.InteropServices;

namespace Rendition;

/// <summary>One step of a pool's simulation: from this time, this long, with the particles numbered from the first up to the end born in it.</summary>
internal readonly record struct PoolStep(float Time, float Seconds, long FirstBirth, long EndBirth);

/// <summary>
/// What one drawn pool needs this frame: clear its run first when <see cref="Reset"/>, take the steps in order,
/// then draw it <see cref="Blend"/> of the way from its last state but one to its last. <see cref="Seed"/> is the draw's.
/// </summary>
internal readonly record struct PoolWork(
    PoolRange Range, ParticleProgram Program, Matrix4x4 Transform, bool Reset, ReadOnlyMemory<PoolStep> Steps, float Blend, uint Seed,
    PoolFamily Family)
{
    /// <summary>The draw's model parts, for a pool drawn as models; null otherwise and for a pool started by events.</summary>
    public DrawItem[]? Model { get; init; }
}

/// <summary>
/// How a pool takes part in events. It steps in <see cref="Generation"/>, after the pools whose events start it: how
/// many pools up the chain its first one is. A pool started by another's events spawns <see cref="PerEvent"/> particles
/// for each, and births none of its own. <see cref="Hits"/> and <see cref="Deaths"/> are the work of the pools this
/// one's hits and deaths start, or -1 for none.
/// </summary>
internal readonly record struct PoolFamily(int Generation, int PerEvent, int Hits, int Deaths)
{
    /// <summary>A pool that neither starts another nor is started by one.</summary>
    public static PoolFamily Alone => new(0, 0, -1, -1);
}

/// <summary>
/// The pools of the simulated emitters, one for each key drawn, and the steps each one takes this frame.
/// A pool's states sit on its tick from age 0, so the same ages give the same steps. A new pool, or one drawn at a
/// smaller age than before, starts again one lifetime back, since anything born earlier is gone by then. A pool
/// not drawn in a frame, or drawn past its end, is freed when the frame ends. A pool that doesn't fit in the
/// buffer gets no work and tries again next frame.
/// </summary>
internal sealed class ParticlePools(int capacity = Particle.MaxSimulated)
{
    /// <summary>The most steps one pool takes in a frame. A longer gap is crossed in longer steps, every birth still in.</summary>
    public const int MaxStepsPerFrame = 240;

    private const long Golden = unchecked((long)0x9E3779B97F4A7C15UL);

    private readonly Dictionary<long, Pool> _pools = [];
    private readonly List<DrawnPool> _drawn = [];
    private readonly List<int> _workOf = [];
    private readonly HashSet<long> _drawnKeys = [];
    private readonly List<long> _gone = [];
    private readonly PoolRanges _ranges = new(capacity);
    private readonly List<PoolWork> _work = [];
    private readonly PoolSteps _steps = new();

    /// <summary>What each drawn pool needs this frame, ready once the frame has ended.</summary>
    public ReadOnlySpan<PoolWork> Work => CollectionsMarshal.AsSpan(_work);

    /// <summary>A pool's run given back, for the renderer to clear.</summary>
    public event Action<PoolRange>? Freed;

    public void BeginFrame()
    {
        _drawn.Clear();
        _drawnKeys.Clear();
        _work.Clear();
    }

    /// <summary>
    /// Asks for a pool for this key this frame. Keys needn't be unique: each draw is its own pool, and the n-th
    /// draw of a key in a frame keeps the n-th one's pool from frame to frame, so loops that share a key work.
    /// The emitters its hits and deaths start each get a pool of their own, stepped along with it.
    /// </summary>
    public void Draw(in SimulatedParticleDraw draw)
    {
        if (draw.Age >= draw.Program.Duration)
        {
            return;
        }

        Add(draw, -1, null);
    }

    // Adds the draw, then a draw for each emitter its events start, right after it.
    private void Add(in SimulatedParticleDraw draw, int parent, (ParticleProgram Program, int PerEvent, ParticleEvent On)? started)
    {
        long key = draw.Key;
        for (long n = 1; !_drawnKeys.Add(key); n++)
        {
            key = unchecked(draw.Key + n * Golden);
        }

        int index = _drawn.Count;
        _drawn.Add(new DrawnPool(draw with { Key = key }, parent, started));
        var children = draw.Program.Children;
        for (int i = 0; i < children.Length; i++)
        {
            long childKey = unchecked((key ^ (i + 1)) * Golden);
            uint childSeed = unchecked((draw.Seed ^ (uint)(i + 1)) * 0x9E3779B9u);
            Add(draw with { Key = childKey, Program = children[i].Program, Seed = childSeed }, index, children[i]);
        }
    }

    /// <summary>Frees the pools not drawn, then works out the steps of the ones that were.</summary>
    public void EndFrame()
    {
        FreeUndrawn();
        _steps.Clear(_drawn.Count * MaxStepsPerFrame);
        _workOf.Clear();
        foreach (var drawn in _drawn)
        {
            _workOf.Add(drawn.StartedBy is { } child ? Start(drawn.Draw, _workOf[drawn.Parent], child) : Run(drawn.Draw));
        }
    }

    // Steps a pool drawn by itself, and gives its work's index, or -1 when it got none.
    private int Run(in SimulatedParticleDraw draw)
    {
        if (Claim(draw, out bool made) is not { } pool)
        {
            return -1;
        }

        bool reset = pool.StartsAgain(draw) || made;
        int first = _steps.Count;
        float blend = pool.Advance(_steps, draw, reset);
        pool.LastAge = draw.Age;
        _work.Add(new PoolWork(pool.Range, draw.Program, draw.Transform, reset, _steps.Since(first), blend, draw.Seed, PoolFamily.Alone) { Model = draw.Model });
        return _work.Count - 1;
    }

    // Steps a pool its parent's events start alongside the parent, with no births of its own, and links the parent to it.
    private int Start(in SimulatedParticleDraw draw, int parentWork, (ParticleProgram Program, int PerEvent, ParticleEvent On) child)
    {
        if (parentWork < 0 || Claim(draw, out bool made) is not { } pool)
        {
            return -1;
        }

        var above = _work[parentWork];
        int first = _steps.Count;
        foreach (var step in above.Steps.Span)
        {
            _steps.Add(step with { FirstBirth = 0, EndBirth = 0 });
        }

        var family = new PoolFamily(above.Family.Generation + 1, child.PerEvent, -1, -1);
        _work.Add(new PoolWork(pool.Range, draw.Program, draw.Transform, made || above.Reset, _steps.Since(first), above.Blend, draw.Seed, family));
        int index = _work.Count - 1;
        _work[parentWork] = above with
        {
            Family = child.On == ParticleEvent.Hit ? above.Family with { Hits = index } : above.Family with { Deaths = index },
        };
        return index;
    }

    private void FreeUndrawn()
    {
        _gone.Clear();
        foreach (var (key, _) in _pools)
        {
            if (!_drawnKeys.Contains(key))
            {
                _gone.Add(key);
            }
        }

        foreach (long key in _gone)
        {
            Free(key);
        }
    }

    // The key's pool, made when it's new or its program changed. Null when it doesn't fit.
    private Pool? Claim(in SimulatedParticleDraw draw, out bool made)
    {
        made = false;
        if (_pools.TryGetValue(draw.Key, out var pool))
        {
            if (pool.Program == draw.Program)
            {
                return pool;
            }

            Free(draw.Key);
        }

        made = true;
        if (_ranges.Take(draw.Program.Settings.Count) is not { } range)
        {
            return null;
        }

        pool = new Pool(range, draw.Program) { Tick = draw.TickSeconds };
        _pools.Add(draw.Key, pool);
        return pool;
    }

    private void Free(long key)
    {
        var pool = _pools[key];
        _pools.Remove(key);
        _ranges.Give(pool.Range);
        Freed?.Invoke(pool.Range);
    }

    // A draw this frame, and for one another's events start, the draw that starts it and how.
    private readonly record struct DrawnPool(SimulatedParticleDraw Draw, int Parent, (ParticleProgram Program, int PerEvent, ParticleEvent On)? StartedBy);

    // Every pool's steps this frame, one after another.
    private sealed class PoolSteps
    {
        private PoolStep[] _steps = [];

        public int Count { get; private set; }

        public void Clear(int room)
        {
            if (_steps.Length < room)
            {
                _steps = new PoolStep[room];
            }

            Count = 0;
        }

        public void Add(in PoolStep step) => _steps[Count++] = step;

        public ReadOnlyMemory<PoolStep> Since(int first) => new(_steps, first, Count - first);
    }

    private sealed class Pool(PoolRange range, ParticleProgram program)
    {
        public PoolRange Range { get; } = range;

        public ParticleProgram Program { get; } = program;

        /// <summary>The longest a particle lives, so nothing born earlier than this before the age is left.</summary>
        public double Longest => Program.Settings.Lifetime * (1.0 + Program.Settings.LifetimeSpread);

        public float Tick { get; set; }

        public float LastAge { get; set; }

        /// <summary>The tick the last state sits on.</summary>
        public long State { get; set; }

        /// <summary>The time of the state before the last, which a blend starts from.</summary>
        public double Previous { get; set; }

        // Whether drawn again it has to start again: drawn younger, on another tick, or more than a lifetime ahead.
        public bool StartsAgain(in SimulatedParticleDraw draw)
        {
            // Past a lifetime ahead every particle would die before the age anyway, so warming up again gives the
            // same particles in fewer steps, where longer steps would let the births in each one die in it.
            bool again = draw.Age < LastAge || Tick != draw.TickSeconds || draw.Age - (State * (double)Tick) > Longest;
            Tick = draw.TickSeconds;
            return again;
        }

        // Steps on its tick until its last state is past the age, and gives how far to blend towards it.
        public float Advance(PoolSteps steps, in SimulatedParticleDraw draw, bool reset)
        {
            double tick = draw.TickSeconds;
            double age = draw.Age;
            if (reset)
            {
                State = (long)Math.Floor(Math.Max(0.0, age - Longest) / tick);
                Previous = (State - 1) * tick;
            }

            long target = (long)Math.Floor(age / tick) + 1;
            if (target > State)
            {
                Steps(steps, State * tick, target * tick, (int)Math.Min(target - State, MaxStepsPerFrame));
                State = target;
            }

            double last = State * tick;
            return (float)Math.Clamp((age - Previous) / (last - Previous), 0.0, 1.0);
        }

        private void Steps(PoolSteps steps, double from, double to, int count)
        {
            var settings = Program.Settings;
            double seconds = (to - from) / count;
            long births = settings.Birth.BirthsBefore((float)from, settings.Count);
            for (int i = 0; i < count; i++)
            {
                double start = from + i * seconds;
                double end = i == count - 1 ? to : start + seconds;
                long endBirths = settings.Birth.BirthsBefore((float)end, settings.Count);
                steps.Add(new PoolStep((float)start, (float)seconds, births, endBirths));
                births = endBirths;
            }

            Previous = to - seconds;
        }
    }
}
