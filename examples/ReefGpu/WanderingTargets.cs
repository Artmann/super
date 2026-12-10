using System.Numerics;
using Reef;
using Super;

namespace ReefGpu;

/// <summary>
/// Where each school is heading: a spot in the open water, picked again after a while. Reef's schools pick again on
/// reaching theirs, but that needs the fish's places on the CPU, and these never leave the GPU.
/// </summary>
internal sealed class WanderingTargets
{
    private const float MinSeconds = 12f;
    private const float MaxSeconds = 30f;

    private readonly ReefSettings _settings;
    private readonly RandomStream _random;
    private readonly Vector4[] _targets;
    private readonly float[] _secondsLeft;

    public WanderingTargets(ReefSettings settings, RandomStream random, int schools)
    {
        _settings = settings;
        _random = random;
        _targets = new Vector4[Math.Max(1, schools)];
        _secondsLeft = new float[_targets.Length];
        for (int school = 0; school < _targets.Length; school++)
        {
            _targets[school] = new Vector4(SchoolTargets.Pick(settings, random), 0f);
            // Staggered, so the schools don't all turn at once.
            _secondsLeft[school] = random.Between(0f, MaxSeconds);
        }
    }

    /// <summary>Each school's target, as xyz.</summary>
    public ReadOnlySpan<Vector4> Targets => _targets;

    /// <summary>Moves on any school whose time is up, and says whether one did.</summary>
    public bool Update(float seconds)
    {
        bool moved = false;
        for (int school = 0; school < _targets.Length; school++)
        {
            _secondsLeft[school] -= seconds;
            if (_secondsLeft[school] <= 0f)
            {
                _targets[school] = new Vector4(SchoolTargets.Pick(_settings, _random), 0f);
                _secondsLeft[school] = _random.Between(MinSeconds, MaxSeconds);
                moved = true;
            }
        }

        return moved;
    }
}
