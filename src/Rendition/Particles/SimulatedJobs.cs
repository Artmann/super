using System.Numerics;
using System.Runtime.InteropServices;

namespace Rendition;

/// <summary>Four words, as a <c>uvec4</c> or an <c>ivec4</c> reads them.</summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct GpuWords(uint X, uint Y, uint Z, uint W = 0);

/// <summary>One pool's job as the shaders read it: PoolJob in particle_pool.glsl, 240 bytes.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GpuJob
{
    public Matrix4x4 ToWorld;
    public Vector4 CentreBlend;
    public Vector4 UpDrawBack;
    public Vector4 Life;
    public Quaternion Facing;
    public Vector4 Sprite;
    public GpuWords Range;
    public GpuWords SpawnUpdate;
    public GpuWords WriteSeed;
    public GpuWords Steps;
    public GpuWords SpriteIds;
    public GpuWords Book;
}

/// <summary>One step of a pool as the shaders read it: PoolStep in particle_pool.glsl, 32 bytes.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GpuStep
{
    public Vector4 Times;
    public GpuWords Births;
}

/// <summary>
/// Turns the pools' work for a frame into what the shaders read: a job for each pool, its steps, and the ops and tables
/// of every program drawn, packed one after another with each op's tables moved to where they land.
/// </summary>
internal sealed class SimulatedJobs
{
    private readonly Dictionary<ParticleProgram, (uint Ops, uint Tables)> _packed = new(ReferenceEqualityComparer.Instance);
    private readonly List<ParticleOp> _ops = [];
    private readonly List<Vector4> _tables = [];
    private readonly List<GpuJob> _jobs = [];
    private readonly List<GpuStep> _steps = [];

    public ReadOnlySpan<GpuJob> Jobs => CollectionsMarshal.AsSpan(_jobs);

    public ReadOnlySpan<GpuStep> Steps => CollectionsMarshal.AsSpan(_steps);

    public ReadOnlySpan<ParticleOp> Ops => CollectionsMarshal.AsSpan(_ops);

    public ReadOnlySpan<Vector4> Tables => CollectionsMarshal.AsSpan(_tables);

    /// <summary>The most slots any job has, and the most sort keys.</summary>
    public (int Slots, int Keys) Most { get; private set; }

    /// <summary>Packs this frame's work.</summary>
    public void Pack(ReadOnlySpan<PoolWork> work)
    {
        _packed.Clear();
        _ops.Clear();
        _tables.Clear();
        _jobs.Clear();
        _steps.Clear();
        Most = (0, 0);
        foreach (var one in work)
        {
            Add(one);
        }

        // A buffer can't be empty, so there is always one op, one row and one step.
        if (_ops.Count == 0)
        {
            _ops.Add(default);
        }

        if (_steps.Count == 0)
        {
            _steps.Add(default);
        }

        if (_tables.Count == 0)
        {
            _tables.Add(default);
        }
    }

    private void Add(in PoolWork work)
    {
        int keyCount = (int)BitOperations.RoundUpToPowerOf2((uint)work.Range.Count);
        _jobs.Add(JobOf(work, PackProgram(work.Program).Ops, (uint)_steps.Count, keyCount));
        foreach (var step in work.Steps.Span)
        {
            _steps.Add(StepOf(step, work.Program.Settings));
        }

        Most = (Math.Max(Most.Slots, work.Range.Count), Math.Max(Most.Keys, keyCount));
    }

    // The pool's job, its ops from ops in the packed ops and its steps from firstStep in the packed steps.
    private static GpuJob JobOf(in PoolWork work, uint ops, uint firstStep, int keyCount)
    {
        var program = work.Program;
        var settings = program.Settings;
        var sprite = settings.Sprite;
        var last = work.Steps.Span.IsEmpty ? default : work.Steps.Span[^1];
        var up = Vector3.TransformNormal(Vector3.UnitY, work.Transform);
        bool angled = !float.IsNaN(sprite.StartAngle);
        uint spawn = (uint)program.Spawn.Length;
        uint update = (uint)program.Update.Length;
        return new GpuJob
        {
            ToWorld = work.Transform,
            CentreBlend = new Vector4(work.Transform.Translation, work.Blend),
            UpDrawBack = new Vector4(up.LengthSquared() > 1e-12f ? Vector3.Normalize(up) : Vector3.UnitY, (1f - work.Blend) * last.Seconds),
            Life = new Vector4(settings.Lifetime, settings.LifetimeSpread, settings.Birth.A, settings.Birth.B),
            Facing = Particle.FacingOf(work.Transform),
            Sprite = new Vector4(sprite.FramesPerSecond, sprite.StretchSeconds, angled ? sprite.StartAngle : 0f, angled ? 1f : 0f),
            Range = new GpuWords((uint)work.Range.First, (uint)work.Range.Count, (uint)work.Range.First * 2, (uint)keyCount),
            SpawnUpdate = new GpuWords(ops, spawn, ops + spawn, update),
            WriteSeed = new GpuWords(ops + spawn + update, (uint)program.Write.Length, work.Seed, (uint)settings.Birth.Kind),
            Steps = new GpuWords(firstStep, (uint)work.Steps.Length, work.Reset ? 1u : 0u, (uint)settings.Count),
            SpriteIds = new GpuWords((uint)sprite.Texture, (uint)sprite.Generation, (uint)sprite.Flags, sprite.PickOne ? 1u : 0u),
            Book = new GpuWords((uint)Math.Max(sprite.Columns, 1), (uint)Math.Max(sprite.Rows, 1), 0),
        };
    }

    // A step's births, and the seconds from the end of the step back to the start of its first birth's share of the time,
    // worked out in doubles here, so the GPU only ever adds small numbers to it.
    private static GpuStep StepOf(in PoolStep step, in ParticleProgramSettings settings)
    {
        var birth = settings.Birth;
        double end = (double)step.Time + step.Seconds;
        double start = birth.Kind switch
        {
            ParticleBirthKind.Over => (double)birth.A * step.FirstBirth / settings.Count,
            ParticleBirthKind.Rate => step.FirstBirth / (double)birth.A,
            _ => 0.0,
        };
        return new GpuStep
        {
            Times = new Vector4(step.Seconds, (float)(end - start), 0f, 0f),
            Births = new GpuWords(
                unchecked((uint)step.FirstBirth), (uint)Math.Min(step.EndBirth - step.FirstBirth, settings.Count), (uint)(step.FirstBirth % settings.Count)),
        };
    }

    // Where the program's ops start in the packed ops, adding them the first time it is seen this frame.
    private (uint Ops, uint Tables) PackProgram(ParticleProgram program)
    {
        if (_packed.TryGetValue(program, out var at))
        {
            return at;
        }

        at = ((uint)_ops.Count, (uint)_tables.Count);
        foreach (var stage in (ReadOnlySpan<ParticleOp[]>)[program.Spawn, program.Update, program.Write])
        {
            foreach (var op in stage)
            {
                _ops.Add(Moved(op, at.Tables));
            }
        }

        _tables.AddRange(program.Tables);
        _packed.Add(program, at);
        return at;
    }

    private static ParticleOp Moved(ParticleOp op, uint tables)
    {
        if (op.TableCount > 0)
        {
            op.Table += tables;
        }

        if (op.Code == ParticleOpCode.LookGradientBetween)
        {
            op.B.X += tables;
        }

        return op;
    }
}
