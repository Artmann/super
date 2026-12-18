using System.Numerics;
using System.Runtime.InteropServices;

namespace Rendition;

/// <summary>One step of a pool's simulation: from this time, this long, with the particles numbered from the first up to the end born in it.</summary>
internal readonly record struct PoolStep(float Time, float Seconds, long FirstBirth, long EndBirth);

/// <summary>
/// What one drawn pool needs this frame: clear its run first when <see cref="Reset"/>, take the steps in order,
/// then draw it <see cref="Blend"/> of the way from its last state but one to its last.
/// </summary>
internal readonly record struct PoolWork(
    int Pool, PoolRange Range, ParticleProgram Program, Matrix4x4 Transform, bool Reset, ReadOnlyMemory<PoolStep> Steps, float Blend);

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

    private readonly Dictionary<long, Pool> _pools = [];
    private readonly List<SimulatedParticleDraw> _drawn = [];
    private readonly HashSet<long> _drawnKeys = [];
    private readonly List<long> _gone = [];
    private readonly Stack<int> _freeIds = new();
    private readonly PoolRanges _ranges = new(capacity);
    private readonly List<PoolWork> _work = [];
    private PoolStep[] _steps = [];
    private int _stepCount;

    /// <summary>What each drawn pool needs this frame, ready once the frame has ended.</summary>
    public ReadOnlySpan<PoolWork> Work => CollectionsMarshal.AsSpan(_work);

    /// <summary>A pool's run given back, for the renderer to clear.</summary>
    public event Action<PoolRange>? Freed;

    public void BeginFrame()
    {
        _drawn.Clear();
        _drawnKeys.Clear();
        _work.Clear();
        _stepCount = 0;
    }

    /// <summary>Asks for a pool for this key this frame. The same key twice is one pool, stepped once.</summary>
    public void Draw(in SimulatedParticleDraw draw)
    {
        if (draw.Age < draw.Program.Duration && _drawnKeys.Add(draw.Key))
        {
            _drawn.Add(draw);
        }
    }

    /// <summary>Frees the pools not drawn, then works out the steps of the ones that were.</summary>
    public void EndFrame()
    {
        FreeUndrawn();
        if (_steps.Length < _drawn.Count * MaxStepsPerFrame)
        {
            _steps = new PoolStep[_drawn.Count * MaxStepsPerFrame];
        }

        foreach (var draw in _drawn)
        {
            if (Claim(draw, out bool reset) is not { } pool)
            {
                continue;
            }

            int first = _stepCount;
            float blend = Advance(pool, draw, reset);
            pool.LastAge = draw.Age;
            _work.Add(new PoolWork(
                pool.Id, pool.Range, draw.Program, draw.Transform, reset, new ReadOnlyMemory<PoolStep>(_steps, first, _stepCount - first), blend));
        }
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

    // The key's pool, made when it's new or its program changed, with whether it starts again. Null when it doesn't fit.
    private Pool? Claim(in SimulatedParticleDraw draw, out bool reset)
    {
        if (_pools.TryGetValue(draw.Key, out var pool))
        {
            if (pool.Program == draw.Program)
            {
                reset = draw.Age < pool.LastAge || pool.Tick != draw.TickSeconds;
                pool.Tick = draw.TickSeconds;
                return pool;
            }

            Free(draw.Key);
        }

        reset = true;
        if (_ranges.Take(draw.Program.Settings.Count) is not { } range)
        {
            return null;
        }

        pool = new Pool(_freeIds.Count > 0 ? _freeIds.Pop() : _pools.Count, range, draw.Program) { Tick = draw.TickSeconds };
        _pools.Add(draw.Key, pool);
        return pool;
    }

    private void Free(long key)
    {
        var pool = _pools[key];
        _pools.Remove(key);
        _ranges.Give(pool.Range);
        _freeIds.Push(pool.Id);
        Freed?.Invoke(pool.Range);
    }

    // Steps the pool on its tick until its last state is past the age, and gives how far to blend towards it.
    private float Advance(Pool pool, in SimulatedParticleDraw draw, bool reset)
    {
        double tick = draw.TickSeconds;
        double age = draw.Age;
        if (reset)
        {
            var settings = pool.Program.Settings;
            double longest = settings.Lifetime * (1.0 + settings.LifetimeSpread);
            pool.State = (long)Math.Floor(Math.Max(0.0, age - longest) / tick);
            pool.Previous = (pool.State - 1) * tick;
        }

        long target = (long)Math.Floor(age / tick) + 1;
        if (target > pool.State)
        {
            Steps(pool, pool.State * tick, target * tick, (int)Math.Min(target - pool.State, MaxStepsPerFrame));
            pool.State = target;
        }

        double last = pool.State * tick;
        return (float)Math.Clamp((age - pool.Previous) / (last - pool.Previous), 0.0, 1.0);
    }

    private void Steps(Pool pool, double from, double to, int count)
    {
        var settings = pool.Program.Settings;
        double seconds = (to - from) / count;
        long births = settings.Birth.BirthsBefore((float)from, settings.Count);
        for (int i = 0; i < count; i++)
        {
            double start = from + i * seconds;
            double end = i == count - 1 ? to : start + seconds;
            long endBirths = settings.Birth.BirthsBefore((float)end, settings.Count);
            _steps[_stepCount++] = new PoolStep((float)start, (float)seconds, births, endBirths);
            births = endBirths;
        }

        pool.Previous = to - seconds;
    }

    private sealed class Pool(int id, PoolRange range, ParticleProgram program)
    {
        public int Id { get; } = id;

        public PoolRange Range { get; } = range;

        public ParticleProgram Program { get; } = program;

        public float Tick { get; set; }

        public float LastAge { get; set; }

        /// <summary>The tick the last state sits on.</summary>
        public long State { get; set; }

        /// <summary>The time of the state before the last, which a blend starts from.</summary>
        public double Previous { get; set; }
    }
}
