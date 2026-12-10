using System.Numerics;
using Reef;
using Rendition;
using Super;

namespace ReefGpu;

/// <summary>
/// Every fish on the GPU. Each step, three compute shaders run in turn: one empties the grid, one copies each fish to a
/// snapshot and drops it in its grid cell, and one steers each fish by the snapshot of the fish in the cells round it,
/// as Reef's <c>Boids</c> does, moves it, and writes where it's drawn. The renderer draws the fish from there. The CPU
/// writes the fish once, at the start, and after that only the schools' targets, so nothing is read back.
/// </summary>
internal sealed class Shoal
{
    // How many steps one frame may catch up on, so a slow frame stays within the dispatches a frame allows. A frame
    // slower than that drops the rest, and the fish slow down with it.
    private const int MaxStepsPerFrame = 8;
    private const int GroupSize = 64;

    private readonly ModelRef[] _models;
    private readonly (int First, int Count)[] _ranges;
    private readonly ShoalBuffers _buffers;
    private readonly WanderingTargets _targets;
    private readonly ComputeGroups _fishGroups;
    private readonly ComputeGroups _cellGroups;
    private readonly int _fishCount;
    private readonly Vector3 _center;
    private readonly float _radius;

    private int _stepsWaiting;
    private float _stepSeconds;
    private bool _targetsMoved = true;

    public Shoal(ReefSettings settings, ModelRef[] models, StartingFish[] fish, int schools, RandomStream random)
    {
        _models = models;
        _fishCount = fish.Length;

        // In species order, so each species is one run of placings, drawn with its own model.
        var ordered = fish.OrderBy(start => start.Species).ToArray();
        _ranges = new (int, int)[models.Length];
        int first = 0;
        for (int kind = 0; kind < models.Length; kind++)
        {
            int count = fish.Count(start => start.Species == kind);
            _ranges[kind] = (first, count);
            first += count;
        }

        _buffers = new ShoalBuffers(settings, ordered, schools);
        _targets = new WanderingTargets(settings, random, schools);
        _fishGroups = new ComputeGroups((_fishCount + GroupSize - 1) / GroupSize);
        _cellGroups = new ComputeGroups((_buffers.CellCount + GroupSize - 1) / GroupSize);

        // A ball round all the water: the fish never leave it.
        _center = new Vector3(0f, settings.SurfaceHeight / 2f, 0f);
        _radius = MathF.Sqrt(settings.Radius * settings.Radius + _center.Y * _center.Y) + 4f;
    }

    /// <summary>Queues a step for the next frame, and moves on any school whose time at its target is up.</summary>
    public void Update(float seconds)
    {
        _stepSeconds = seconds;
        _stepsWaiting = Math.Min(_stepsWaiting + 1, MaxStepsPerFrame);
        _targetsMoved |= _targets.Update(seconds);
    }

    /// <summary>Runs the steps waiting since the last frame, and draws every fish where the last of them left it.</summary>
    public void Draw(ViewShaderInputs inputs)
    {
        if (_fishCount == 0)
        {
            return;
        }

        if (_targetsMoved)
        {
            _buffers.WriteTargets(_targets.Targets);
            _targetsMoved = false;
        }

        _buffers.Bind(inputs);
        var step = new Vector4(_stepSeconds, 0f, 0f, 0f);
        for (int i = 0; i < _stepsWaiting; i++)
        {
            inputs.Dispatch("shoal_clear_cells.comp", _cellGroups, step);
            inputs.Dispatch("shoal_sort.comp", _fishGroups, step);
            inputs.Dispatch("shoal_steer.comp", _fishGroups, step);
        }

        _stepsWaiting = 0;
        for (int kind = 0; kind < _models.Length; kind++)
        {
            var (first, count) = _ranges[kind];
            if (count > 0)
            {
                inputs.Placed(_models[kind], _buffers.Placings, count, _center, _radius, first: first);
            }
        }
    }
}
