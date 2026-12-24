using System.Numerics;

namespace Super;

/// <summary>A foot's neutral model-space point and the fraction of a cycle at which it lifts.</summary>
public readonly record struct StepPattern(Vector3 Home, float Phase);

/// <summary>Plan independent world-space steps. A missed probe leaves the previous foothold in place.</summary>
public sealed class Gait
{
    private readonly StepPattern[] _pattern;
    private readonly Step[] _steps;
    private double _clock;

    public Gait(params StepPattern[] pattern)
    {
        if (pattern.Length == 0 || pattern.Any(p => !(p.Phase >= 0 && p.Phase < 1)))
        {
            throw new ArgumentException("Supply feet with phases in [0,1).");
        }

        _pattern = [.. pattern];
        _steps = new Step[pattern.Length];
    }

    public float CycleSeconds { get; set; } = 0.6f;
    public float Lift { get; set; } = 0.17f;
    public float SwingFraction { get; set; } = 0.4f;
    public Vector3 this[int foot] => _steps[foot].Point;
    public bool HasContact(int foot) => _steps[foot].Valid;
    public bool Planted(int foot) => _steps[foot].Valid && !_steps[foot].Moving;

    public void Reset()
    {
        _clock = 0;
        Array.Clear(_steps);
    }

    public void Update(IGroundQuery ground, Matrix4x4 world, Vector3 velocity, GameTime time)
    {
        if (!(CycleSeconds > 0 && SwingFraction > 0 && SwingFraction < 1 && Lift >= 0))
        {
            throw new InvalidOperationException("Use a positive cycle, a swing fraction between zero and one and nonnegative lift.");
        }

        _clock += time.DeltaSeconds / CycleSeconds;
        for (int i = 0; i < _steps.Length; i++)
        {
            var home = Vector3.Transform(_pattern[i].Home, world);
            double cycle = _clock - _pattern[i].Phase;
            ref var step = ref _steps[i];
            if (!step.Valid && ground.Probe(home, out var hit))
            {
                step = new Step { Valid = true, Point = home with { Y = hit.Height }, Cycle = -1 };
                step.End = step.Point;
            }

            if (step.Valid)
            {
                var goal = home + velocity * (CycleSeconds * (1 + SwingFraction) * 0.5f);
                Plan(ref step, ground, goal, cycle);
            }
        }
    }

    private void Plan(ref Step step, IGroundQuery ground, Vector3 goal, double cycle)
    {
        double index = Math.Floor(cycle);
        float t = (float)(cycle - index) / SwingFraction;
        if (index > step.Cycle)
        {
            step.Cycle = index;
            step.Start = step.End;
            step.Moving = false;
            if (Vector3.DistanceSquared(goal with { Y = step.End.Y }, step.End) > 1e-6f && ground.Probe(goal, out var hit))
            {
                step.End = goal with { Y = hit.Height };
                step.Moving = true;
            }
        }

        if (t >= 1 || !step.Moving)
        {
            step.Point = step.End;
            step.Moving = false;
            return;
        }

        step.Point = Vector3.Lerp(step.Start, step.End, t * t * (3 - 2 * t)) + Vector3.UnitY * (4 * Lift * t * (1 - t));
    }

    public void Draw(DebugDraw draw)
    {
        foreach (var step in _steps)
        {
            if (step.Valid)
            {
                draw.Line(step.Point, step.End, Color.White, SkeletonDebug.Look);
                draw.Sphere(step.End, 0.04f, Color.Green, SkeletonDebug.Look);
            }
        }
    }

    private struct Step
    {
        public bool Valid, Moving;
        public double Cycle;
        public Vector3 Start, End, Point;
    }
}
